namespace K4os.Orleans.GrainDirectory.NATS.Internal;

/// <summary>
/// Directory protocol on top of <see cref="DirectoryStore"/>. Write order is chosen so that a crash
/// leaves only orphan index entries, which are harmless and removed by cleanup.
/// </summary>
internal class DirectoryOperations
{
    private const int MaxRegisterAttempts = 3;

    private readonly DirectoryStore _store;
    private readonly TimeSpan _registryRefresh;
    private readonly Dictionary<string, DateTime> _ensuredSilos = new(); // silo -> when to check again

    public DirectoryOperations(DirectoryStore store, TimeSpan? registryRefresh = null)
    {
        _store = store;
        _registryRefresh = registryRefresh ?? TimeSpan.FromHours(1);
    }

    public async Task<GrainAddress?> Register(GrainAddress address, CancellationToken token)
    {
        var silo = DirectoryKeys.EncodeSilo(address.SiloAddress!);
        var grain = DirectoryKeys.EncodeGrain(address.GrainId);
        await EnsureRegistered(silo, token);
        for (var attempt = 0; attempt < MaxRegisterAttempts; attempt++)
        {
            var winner = await TryRegister(address, silo, grain, token);
            if (winner is not null) return winner;
        }
        throw new InvalidOperationException($"Failed to register {address.GrainId}: entry keeps disappearing");
    }

    // index first, then primary: orphan index is harmless, orphan primary would be lost
    private async Task<GrainAddress?> TryRegister(
        GrainAddress address, string silo, string grain, CancellationToken token)
    {
        var indexKey = DirectoryKeys.Index(silo, grain);
        var primaryKey = DirectoryKeys.Primary(grain);
        await _store.PutAddress(indexKey, address, token);
        if (await _store.TryCreateAddress(primaryKey, address, token) is not null) return address;

        var existing = await _store.GetAddress(primaryKey, token);
        if (existing is null) return null; // removed between create and read, try again
        await RollbackIndex(address, existing.Value.Value!, indexKey, token);
        return existing.Value.Value;
    }

    private async Task RollbackIndex(
        GrainAddress loser, GrainAddress winner, string indexKey, CancellationToken token)
    {
        if (winner.Equals(loser)) return;
        // same silo shares the index key with the winner, so it needs to be restored, not removed
        if (Equals(winner.SiloAddress, loser.SiloAddress)) await _store.PutAddress(indexKey, winner, token);
        else await _store.Delete(indexKey, token);
    }

    private async Task EnsureRegistered(string silo, CancellationToken token)
    {
        if (IsFresh(silo)) return;
        await _store.TryCreateRegistry(DirectoryKeys.Registry(silo), token);
        lock (_ensuredSilos) _ensuredSilos[silo] = DateTime.UtcNow + _registryRefresh;
    }

    private bool IsFresh(string silo)
    {
        lock (_ensuredSilos)
            return _ensuredSilos.TryGetValue(silo, out var until) && until > DateTime.UtcNow;
    }

    public async Task<GrainAddress?> Lookup(GrainId grainId, CancellationToken token)
    {
        var key = DirectoryKeys.Primary(DirectoryKeys.EncodeGrain(grainId));
        return (await _store.GetAddress(key, token))?.Value;
    }

    public async Task Unregister(GrainAddress address, CancellationToken token)
    {
        var grain = DirectoryKeys.EncodeGrain(address.GrainId);
        var primaryKey = DirectoryKeys.Primary(grain);
        var existing = await _store.GetAddress(primaryKey, token);
        if (existing is not { Value: { } current } || !current.Matches(address)) return;

        if (!await _store.Delete(primaryKey, existing.Value.Revision, token)) return;
        var silo = DirectoryKeys.EncodeSilo(current.SiloAddress!);
        await _store.Delete(DirectoryKeys.Index(silo, grain), token);
    }

    public async Task<GrainAddress?> Register(
        GrainAddress address, GrainAddress? previous, CancellationToken token)
    {
        if (previous is not null) await Unregister(previous, token);
        return await Register(address, token);
    }

    public async Task UnregisterSilos(IEnumerable<SiloAddress> silos, CancellationToken token)
    {
        foreach (var silo in silos)
            await _store.TryCreateMarker(DirectoryKeys.Tombstone(DirectoryKeys.EncodeSilo(silo)), token);
    }
}
