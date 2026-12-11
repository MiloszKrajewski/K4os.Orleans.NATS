using K4os.Orleans.GrainDirectory.NATS.Configuration;
using Microsoft.Extensions.Logging;

namespace K4os.Orleans.GrainDirectory.NATS.Internal;

/// <summary>
/// Removes entries of dead silos: sweeps tombstones, discovers dead silos nobody reported
/// and repairs missing registry entries. Every unit of work is guarded by a non-blocking lease.
/// </summary>
internal class DirectoryJanitor
{
    private readonly DirectoryStore _store;
    private readonly NatsGrainDirectoryOptions _options;
    private readonly Func<SiloAddress, SiloStatus> _status;
    private readonly ILogger _logger;

    public DirectoryJanitor(
        DirectoryStore store,
        NatsGrainDirectoryOptions options,
        Func<SiloAddress, SiloStatus> status,
        ILogger logger)
    {
        _store = store;
        _options = options;
        _status = status;
        _logger = logger;
    }

    /// <summary>One janitor tick: at most one sweep, then discovery and full scan if they are due.</summary>
    public async Task Tick(CancellationToken token)
    {
        await Guarded("sweep", () => SweepOne(token));
        await Guarded("discovery", () => RunDiscovery(token));
        await Guarded("full scan", () => RunFullScan(token));
    }

    private async Task Guarded(string what, Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { _logger.LogWarning(e, "Grain directory janitor failed ({What})", what); }
    }

    // sweep of tombstones

    public async Task<bool> SweepOne(CancellationToken token)
    {
        var tombstones = await _store.Keys(DirectoryKeys.AllTombstones, token);
        Random.Shared.Shuffle(CollectionsMarshalSpan(tombstones));
        foreach (var tombstone in tombstones)
            if (await TrySweep(DirectoryKeys.SiloOf(tombstone), token)) return true;
        return false;
    }

    private static Span<string> CollectionsMarshalSpan(List<string> list) =>
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);

    private async Task<bool> TrySweep(string silo, CancellationToken token)
    {
        var lease = await StoreLease.TryAcquire(
            _store.Store, DirectoryKeys.SweepLease(silo), _options.SweepLeaseTtl, token);
        if (lease is null) return false;
        var finished = await lease.Hold(t => Sweep(silo, t), token);
        if (finished) await lease.Release(token);
        return finished;
    }

    public async Task Sweep(string silo, CancellationToken token)
    {
        foreach (var indexKey in await _store.Keys(DirectoryKeys.IndexOf(silo), token))
        {
            token.ThrowIfCancellationRequested();
            await SweepEntry(indexKey, silo, token);
        }
        if ((await _store.Keys(DirectoryKeys.IndexOf(silo), token)).Count > 0) return;
        await _store.Delete(DirectoryKeys.Tombstone(silo), token);
        await _store.Delete(DirectoryKeys.Registry(silo), token);
    }

    private async Task SweepEntry(string indexKey, string silo, CancellationToken token)
    {
        var index = await _store.GetAddress(indexKey, token);
        var primaryKey = DirectoryKeys.Primary(DirectoryKeys.GrainOf(indexKey));
        var primary = await _store.GetAddress(primaryKey, token);
        if (index is not null && primary is not null && PointsAt(primary.Value.Value!, index.Value.Value!, silo))
            await _store.Delete(primaryKey, primary.Value.Revision, token);
        await _store.Delete(indexKey, token);
    }

    private static bool PointsAt(GrainAddress primary, GrainAddress indexed, string silo) =>
        primary.SiloAddress is { } address
        && DirectoryKeys.EncodeSilo(address) == silo
        && primary.ActivationId.Equals(indexed.ActivationId);

    // fast discovery

    public async Task<bool> RunDiscovery(CancellationToken token) =>
        await RunScan(
            DirectoryKeys.DiscoveryLease, _options.DiscoveryLeaseTtl, _options.DiscoveryCooldown,
            t => Discover(t), token);

    public async Task Discover(CancellationToken token)
    {
        var tombstones = (await _store.Keys(DirectoryKeys.AllTombstones, token))
            .Select(DirectoryKeys.SiloOf).ToHashSet();
        foreach (var key in await _store.Keys(DirectoryKeys.AllRegistry, token))
        {
            token.ThrowIfCancellationRequested();
            var silo = DirectoryKeys.SiloOf(key);
            if (!tombstones.Contains(silo)) await Examine(key, silo, token);
        }
    }

    private async Task Examine(string registryKey, string silo, CancellationToken token)
    {
        switch (_status(DirectoryKeys.DecodeSilo(silo)))
        {
            case SiloStatus.Dead:
                await _store.TryCreateMarker(DirectoryKeys.Tombstone(silo), token);
                break;
            case SiloStatus.None:
                await ExamineUnknown(registryKey, silo, token);
                break;
            default:
                await ClearUnknown(registryKey, token);
                break;
        }
    }

    // unknown to membership must be seen unknown on two runs before it is tombstoned
    private async Task ExamineUnknown(string registryKey, string silo, CancellationToken token)
    {
        var entry = await _store.GetRegistry(registryKey, token);
        if (entry is not { Value: { } value }) return;
        if (value.UnknownSince is not null)
            await _store.TryCreateMarker(DirectoryKeys.Tombstone(silo), token);
        else
            await _store.TryUpdateRegistry(
                registryKey, value with { UnknownSince = DateTime.UtcNow }, entry.Value.Revision, token);
    }

    private async Task ClearUnknown(string registryKey, CancellationToken token)
    {
        var entry = await _store.GetRegistry(registryKey, token);
        if (entry is not { Value: { UnknownSince: not null } value }) return;
        await _store.TryUpdateRegistry(
            registryKey, value with { UnknownSince = null }, entry.Value.Revision, token);
    }

    // full scan

    public async Task<bool> RunFullScan(CancellationToken token) =>
        await RunScan(
            DirectoryKeys.FullScanLease, _options.FullScanLeaseTtl, _options.FullScanCooldown,
            t => FullScan(t), token);

    public async Task FullScan(CancellationToken token)
    {
        var known = await KnownSilos(token);
        var found = new HashSet<string>();
        await foreach (var key in KeysOf(DirectoryKeys.AllIndexes, token))
            if (found.Add(DirectoryKeys.SiloOf(key)) && !known.Contains(DirectoryKeys.SiloOf(key)))
                await _store.TryCreateRegistry(DirectoryKeys.Registry(DirectoryKeys.SiloOf(key)), token);
    }

    private async Task<HashSet<string>> KnownSilos(CancellationToken token)
    {
        var registry = await _store.Keys(DirectoryKeys.AllRegistry, token);
        var tombstones = await _store.Keys(DirectoryKeys.AllTombstones, token);
        return registry.Concat(tombstones).Select(DirectoryKeys.SiloOf).ToHashSet();
    }

    private async IAsyncEnumerable<string> KeysOf(
        string filter, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var key in _store.Store.GetKeysAsync([filter], default, token)) yield return key;
    }

    // leased scan

    private async Task<bool> RunScan(
        string leaseKey, TimeSpan ttl, TimeSpan cooldown, Func<CancellationToken, Task> scan,
        CancellationToken token)
    {
        var lease = await StoreLease.TryAcquire(_store.Store, leaseKey, ttl, token);
        if (lease is null) return false;
        var finished = await lease.Hold(scan, token);
        if (finished) await lease.Complete(cooldown, token);
        return finished;
    }
}
