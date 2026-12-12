using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Clustering.NATS.Internal;
using K4os.Orleans.NATS;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using Orleans.Configuration;

namespace K4os.Orleans.Clustering.NATS;

/// <summary>Orleans membership table stored in NATS KV bucket.</summary>
/// <remarks>Requires NATS Server 2.11+ (per-key TTL). Bucket keeps a single revision per key.</remarks>
public class NatsMembershipTable: IMembershipTable, ILifecycleParticipant<ISiloLifecycle>, IDisposable
{
    private readonly INatsKVContext _kvContext;
    private readonly string _serviceId;
    private readonly string _clusterId;
    private readonly NatsClusteringOptions _options;
    private readonly ILocalSiloDetails _localSiloDetails;
    private readonly string _bucketName;
    private readonly string _cId;

    // REVIEW: store and reader used to be two separate fields set without a lock in EnsureStore, so two
    // concurrent first calls could leave them pointing at different instances. Now they are one immutable
    // pair, published at once under _initLock.
    private sealed record Connection(INatsKVStore Store, MembershipReader Reader);

    private const int MaxCleanupAttempts = 5;

    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile Connection? _connection;

    // REVIEW: was two sources (_cts for operations, _refreshCts for the refresh loop). Merged into one;
    // consequence: Close() (ApplicationServices stage) now also cancels operations, so any table call made
    // after that stage stopped throws OperationCanceledException. Check this against the silo shutdown order.
    private readonly CancellationTokenSource _cts = new();
    private Task? _refreshTask;
    private int _disposed;

    private readonly object _sync = new();
    private string? _myGuid;
    private MembershipSiloData? _myData;
    private ulong _myGuidRevision;

    /// <summary>Creates membership table.</summary>
    /// <param name="clusterOptions">Cluster options.</param>
    /// <param name="options">Clustering options.</param>
    /// <param name="localSiloDetails">Details of local silo.</param>
    /// <param name="kvContext">Optional KV context, used when options do not provide a connector.</param>
    public NatsMembershipTable(
        IOptions<ClusterOptions> clusterOptions,
        NatsClusteringOptions options,
        ILocalSiloDetails localSiloDetails,
        INatsKVContext? kvContext = null)
    {
        _options = options;
        _localSiloDetails = localSiloDetails;
        _serviceId = clusterOptions.Value.ServiceId;
        _clusterId = clusterOptions.Value.ClusterId;
        _kvContext = options.Connector?.Invoke() ?? kvContext ?? CreateKvContext(options.NatsUrl);
        _bucketName = options.BucketName.NullIfBlank() ?? MembershipKeys.BucketName(_serviceId);
        _cId = MembershipKeys.ClusterPrefix(_clusterId);
    }

    internal static INatsKVContext CreateKvContext(Uri? url)
    {
        var opts = new NatsOpts { Url = (url ?? NatsDefaults.Url).ToString() };
        return new NatsKVContext(new NatsJSContext(new NatsConnection(opts)));
    }

    private Connection Current =>
        _connection ?? throw new InvalidOperationException("Membership store not initialized");

    private INatsKVStore Store => Current.Store;

    private MembershipReader Reader => Current.Reader;

    /// <inheritdoc/>
    public void Participate(ISiloLifecycle lifecycle) =>
        lifecycle.Subscribe(
            OptionFormattingUtilities.Name<NatsMembershipTable>(_clusterId),
            ServiceLifecycleStage.ApplicationServices,
            Init, Close);

    private async Task Init(CancellationToken token = default)
    {
        await EnsureStore(token);
        _refreshTask = Task.Run(RefreshLoop, _cts.Token);
    }

    private async Task Close(CancellationToken token = default)
    {
        await _cts.CancelAsync();
        if (_refreshTask is null) return;

        try
        {
            await _refreshTask;
        }
        catch
        {
            // ignored
        }
    }

    /// <summary>Stops background refresh.</summary>
    public void Dispose()
    {
        // DI may call this once per registration (same instance is registered under several service types)
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task EnsureStore(CancellationToken token = default)
    {
        if (_connection is not null) return;

        await _initLock.WaitAsync(token);
        try { _connection ??= await CreateConnection(token); }
        finally { _initLock.Release(); }
    }

    private async Task<Connection> CreateConnection(CancellationToken token)
    {
        var store = await CreateStore(token);
        return new Connection(store, new MembershipReader(store, _cId));
    }

    private async Task<INatsKVStore> CreateStore(CancellationToken token = default)
    {
        var config = new NatsKVConfig(_bucketName) {
            Description = $"Orleans Membership for service '{_serviceId}'",
            Storage = NatsKVStorageType.File,
            History = 1,
            // History = 1 is mandatory for per-key TTL: with more revisions, expiry of the newest
            // one would reveal the previous (stale) silo entry.
            // LimitMarkerTTL > 0 is what enables AllowMsgTTL (Nats-TTL header, NATS Server 2.11+),
            // which silo entries rely on.
            LimitMarkerTTL = TimeSpan.FromMinutes(5),
        };
        var store = await _kvContext.CreateOrUpdateStoreAsync(config, token);
        await KvTtlValidation.EnsureTtlSupportAsync(store, token);
        return store;
    }

    private async Task RefreshLoop()
    {
        var token = _cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(_options.SiloEntryRefreshInterval, token);
                await TryRefreshMyBlob(token);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task TryRefreshMyBlob(CancellationToken token)
    {
        // REVIEW: S4 bug was here: this snapshot can go stale during the network call below (see UpdateMyRevision)
        var (myGuid, myData, myRevision) = GetMySiloState();
        if (myGuid is null || myData is null) return;

        var encodedAddr = MembershipKeys.EncodeAddr(_localSiloDetails.SiloAddress);
        var blobKey = MembershipKeys.SiloBlobKey(_cId, encodedAddr, myGuid);
        var result = await Store.TryUpdateAsync(
            blobKey, myData, myRevision, _options.SiloEntryTtl, MembershipSerializers.Silo, token);

        if (result.Success) UpdateMyRevision(myGuid, result.Value);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Thrown when bucket does not support per-key TTL.</exception>
    public async Task InitializeMembershipTable(bool tryInitTableVersion)
    {
        var token = _cts.Token;
        await EnsureStore(token);

        if (!tryInitTableVersion) return;

        var dirKey = MembershipKeys.DirectoryKey(_cId);
        var initial = new MembershipDirectory(0, []);
        await Store.TryCreateAsync(dirKey, initial, MembershipSerializers.Directory, token);
    }

    private Task<(MembershipDirectory dir, ulong revision)> ReadDirectory(CancellationToken token) =>
        Reader.ReadDirectory(token);

    /// <inheritdoc/>
    public async Task<MembershipTableData> ReadAll()
    {
        var token = _cts.Token;
        await EnsureStore(token);
        return await Reader.ReadAll(token);
    }

    /// <inheritdoc/>
    public async Task<MembershipTableData> ReadRow(SiloAddress key)
    {
        var token = _cts.Token;
        await EnsureStore(token);
        return await Reader.ReadRow(key, token);
    }

    /// <inheritdoc/>
    public async Task<bool> InsertRow(MembershipEntry entry, TableVersion tableVersion)
    {
        var token = _cts.Token;
        await EnsureStore(token);

        var blob = await TryWriteNewBlob(entry, token);
        if (blob is null) return false;

        if (!await TryAddToDirectory(entry, blob, tableVersion, token))
        {
            await TryDeleteKey(blob.Key, token);
            return false;
        }

        RememberIfLocal(entry, blob);
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> UpdateRow(MembershipEntry entry, string etag, TableVersion tableVersion)
    {
        var token = _cts.Token;
        await EnsureStore(token);

        var (dir, revision) = await ReadDirectory(token);
        if (!IsExpectedRevision(revision, tableVersion)) return false;

        var siloAddress = entry.SiloAddress.ToParsableString();
        var existing = FindSilo(dir, siloAddress);
        if (existing is null || existing.EntryKey != etag) return false;

        var blob = await TryWriteNewBlob(entry, token);
        if (blob is null) return false;

        var silos = ReplaceSilo(dir, siloAddress, blob.Guid);
        if (!await TryCommitDirectory(dir, silos, revision, token))
        {
            await TryDeleteKey(blob.Key, token);
            return false;
        }

        _ = ExpireSiloBlob(SiloBlobKeyOf(entry.SiloAddress, existing.EntryKey), token);
        RememberIfLocal(entry, blob);
        return true;
    }

    private async Task<bool> TryAddToDirectory(
        MembershipEntry entry, NewBlob blob, TableVersion tableVersion, CancellationToken token)
    {
        var (dir, revision) = await ReadDirectory(token);
        var siloAddress = entry.SiloAddress.ToParsableString();
        if (!IsExpectedRevision(revision, tableVersion) || FindSilo(dir, siloAddress) is not null) return false;

        var silos = new List<DirectoryEntry>(dir.Silos) { new(siloAddress, blob.Guid, DateTime.UtcNow) };
        return await TryCommitDirectory(dir, silos, revision, token);
    }

    private async Task<NewBlob?> TryWriteNewBlob(MembershipEntry entry, CancellationToken token)
    {
        var guid = Url64.EncodeGuid(Guid.NewGuid());
        var key = SiloBlobKeyOf(entry.SiloAddress, guid);
        var data = MembershipConverter.ToSiloData(entry);
        var result = await Store.TryCreateAsync(key, data, _options.SiloEntryTtl, MembershipSerializers.Silo, token);
        return result.Success ? new NewBlob(guid, key, data, result.Value) : null;
    }

    private async Task<bool> TryCommitDirectory(
        MembershipDirectory dir, List<DirectoryEntry> silos, ulong revision, CancellationToken token)
    {
        var newDir = new MembershipDirectory(dir.Version + 1, silos);
        return (await TryUpdateDirectory(newDir, revision, token)).HasValue;
    }

    private string SiloBlobKeyOf(SiloAddress address, string guid) =>
        MembershipKeys.SiloBlobKey(_cId, MembershipKeys.EncodeAddr(address), guid);

    private static bool IsExpectedRevision(ulong revision, TableVersion tableVersion) =>
        revision == ParseRevision(tableVersion.VersionEtag);

    private static DirectoryEntry? FindSilo(MembershipDirectory dir, string siloAddress) =>
        dir.Silos.FirstOrDefault(s => s.SiloAddress == siloAddress);

    private static List<DirectoryEntry> ReplaceSilo(MembershipDirectory dir, string siloAddress, string guid) =>
        dir.Silos
            .Select(s => s.SiloAddress == siloAddress ? new DirectoryEntry(siloAddress, guid, DateTime.UtcNow) : s)
            .ToList();

    private void RememberIfLocal(MembershipEntry entry, NewBlob blob)
    {
        if (entry.SiloAddress.Equals(_localSiloDetails.SiloAddress))
            SetMySiloState(blob.Guid, blob.Data, blob.Revision);
    }

    /// <inheritdoc/>
    public async Task UpdateIAmAlive(MembershipEntry entry)
    {
        var token = _cts.Token;
        // REVIEW: UpdateIAmAlive used to skip this; it threw "Membership store not initialized" when called before Init.
        await EnsureStore(token);
        var encodedAddr = MembershipKeys.EncodeAddr(_localSiloDetails.SiloAddress);
        var aliveKey = MembershipKeys.AliveKey(_cId, encodedAddr);
        await PutWithTtl(aliveKey, entry.IAmAliveTime, _options.AliveKeyTtl, token);
    }

    /// <inheritdoc/>
    public async Task CleanupDefunctSiloEntries(DateTimeOffset beforeDate)
    {
        var token = _cts.Token;
        await EnsureStore(token);

        for (var attempt = 0; attempt < MaxCleanupAttempts; attempt++)
        {
            var (dir, revision) = await ReadDirectory(token);
            var siloInfos = await FetchSiloInfos(dir, token);

            var defunctAddresses = siloInfos
                .Where(s => IsDefunct(s, beforeDate))
                .Select(s => s.SiloAddress)
                .ToHashSet();

            if (defunctAddresses.Count == 0) return;

            var cleanSilos = dir.Silos.Where(s => !defunctAddresses.Contains(s.SiloAddress)).ToList();
            var cleanDir = new MembershipDirectory(dir.Version + 1, cleanSilos);
            var result = await TryUpdateDirectory(cleanDir, revision, token);
            if (!result.HasValue) continue;

            foreach (var addr in defunctAddresses)
                await SweepSiloKeys(addr.ToNatsId(), token);

            return;
        }

        // REVIEW: new behavior: used to return silently after 5 conflicting attempts; now throws (spec updated).
        throw new InvalidOperationException(
            $"Could not clean up defunct silo entries: directory kept changing ({MaxCleanupAttempts} attempts)");
    }

    private async Task<List<(string SiloAddress, SiloStatus Status, DateTime EffectiveAliveTime)>>
        FetchSiloInfos(MembershipDirectory dir, CancellationToken token)
    {
        var tasks = dir.Silos.Select(s => FetchSiloInfo(s, token)).ToArray();
        var results = await Task.WhenAll(tasks);
        return results.ToList();
    }

    private async Task<(string SiloAddress, SiloStatus Status, DateTime EffectiveAliveTime)>
        FetchSiloInfo(DirectoryEntry entry, CancellationToken token)
    {
        var encodedAddr = entry.SiloAddress.ToNatsId();
        // REVIEW: private wrappers TryGetSiloBlob/TryGetAliveTime (pure delegation to Reader) were removed.
        var blobTask = Reader.TryGetSiloBlob(encodedAddr, entry.EntryKey, token);
        var aliveTask = Reader.TryGetAliveTime(encodedAddr, token);
        await Task.WhenAll(blobTask, aliveTask);

        // missing blob (expired or never completed) means silo is gone: treat it as dead since creation
        var blob = await blobTask;
        var status = blob is null ? SiloStatus.Dead : (SiloStatus)blob.Status;
        var startTime = blob?.StartTime ?? entry.CreatedAt;

        var aliveTime = await aliveTask;
        var baseTime = aliveTime ?? startTime;
        var effectiveAliveTime = baseTime > startTime ? baseTime : startTime;
        return (entry.SiloAddress, status, effectiveAliveTime);
    }

    private static bool IsDefunct(
        (string SiloAddress, SiloStatus Status, DateTime EffectiveAliveTime) silo,
        DateTimeOffset beforeDate) =>
        silo.EffectiveAliveTime < beforeDate.UtcDateTime
        && silo.Status is not SiloStatus.Active and not SiloStatus.Joining;

    private async Task SweepSiloKeys(string encodedAddr, CancellationToken token)
    {
        var aliveKey = MembershipKeys.AliveKey(_cId, encodedAddr);
        await TryDeleteKey(aliveKey, token);

        var blobPrefix = $"{MembershipKeys.SiloKeyPrefix(_cId, encodedAddr)}.>";
        var blobKeys = new List<string>();
        await foreach (var key in Store.GetKeysAsync([blobPrefix], cancellationToken: token))
            blobKeys.Add(key);
        foreach (var key in blobKeys)
            await TryDeleteKey(key, token);
    }

    /// <inheritdoc/>
    public async Task DeleteMembershipTableEntries(string clusterId)
    {
        var token = _cts.Token;
        await EnsureStore(token);

        var cId = MembershipKeys.ClusterPrefix(clusterId);
        var clusterPrefix = $"{cId}.>";
        var keys = new List<string>();
        await foreach (var key in Store.GetKeysAsync([clusterPrefix], cancellationToken: token))
            keys.Add(key);
        foreach (var key in keys)
            await TryDeleteKey(key, token);
    }

    private async Task<ulong?> TryUpdateDirectory(
        MembershipDirectory newDir, ulong revision, CancellationToken token)
    {
        var key = MembershipKeys.DirectoryKey(_cId);
        var result = await Store.TryUpdateAsync(key, newDir, revision, MembershipSerializers.Directory, token);
        return result.Success ? result.Value : null;
    }

    // Unconditional write (last writer wins) with per-key TTL: KV API offers TTL only on create/update,
    // so this publishes straight to the KV subject with the Nats-TTL header and no revision check.
    private async Task PutWithTtl(string key, DateTime value, TimeSpan ttl, CancellationToken token)
    {
        var headers = new NatsHeaders { ["Nats-TTL"] = ToTtlString(ttl) };
        await Store.JetStreamContext.PublishAsync(
            $"$KV.{_bucketName}.{key}", value, MembershipSerializers.Timestamp, headers: headers, cancellationToken: token);
    }

    // NATS minimum per-message TTL is 1 second
    private static string ToTtlString(TimeSpan ttl) =>
        $"{Math.Max(1L, (long)Math.Ceiling(ttl.TotalSeconds))}s";

    /// <summary>
    /// Replaced blob is not deleted immediately: readers holding a stale directory may still be about to read it.
    /// Instead its TTL is shortened to the refresh interval: a blob not refreshed for that long is not current anyway.
    /// </summary>
    private async Task ExpireSiloBlob(string key, CancellationToken token)
    {
        var current = await Store.TryGetEntryAsync(key, 0, MembershipSerializers.Silo, token);
        if (!current.Success || current.Value.Value is null) return;
        await Store.TryUpdateAsync(
            key, current.Value.Value, current.Value.Revision, _options.SiloEntryRefreshInterval, MembershipSerializers.Silo, token);
    }

    private async Task TryDeleteKey(string key, CancellationToken token)
    {
        await Store.TryDeleteAsync(key, new NatsKVDeleteOpts { Revision = 0 }, token);
    }

    private void SetMySiloState(string guid, MembershipSiloData data, ulong revision)
    {
        lock (_sync)
        {
            _myGuid = guid;
            _myData = data;
            _myGuidRevision = revision;
        }
    }

    private (string? Guid, MembershipSiloData? Data, ulong Revision) GetMySiloState()
    {
        lock (_sync) return (_myGuid, _myData, _myGuidRevision);
    }

    private void UpdateMyRevision(string guid, ulong revision)
    {
        lock (_sync)
        {
            // REVIEW: refresh loop reads state, does a network call, then writes the revision back. If UpdateRow
            // replaced the blob meanwhile (new guid), the old code overwrote the NEW blob's revision with the
            // OLD blob's, so every later refresh failed its CAS and the live silo's blob would expire.
            // Now the revision is stored only when the guid is still the current one.
            if (_myGuid == guid) _myGuidRevision = revision;
        }
    }

    private static ulong ParseRevision(string? etag) =>
        ulong.TryParse(etag, out var revision) ? revision : 0;

    private sealed record NewBlob(string Guid, string Key, MembershipSiloData Data, ulong Revision);
}
