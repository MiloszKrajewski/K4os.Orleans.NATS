using K4os.Orleans.NATS;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;

namespace K4os.Orleans.Clustering.NATS.Internal;

/// <summary>Read-only access to membership data stored in NATS KV bucket.</summary>
internal class MembershipReader
{
    private static readonly NatsSystemJsonSerializer<MembershipDirectory> DirectorySerializer = new();
    private static readonly NatsSystemJsonSerializer<MembershipSiloData> SiloSerializer = new();
    private static readonly NatsUtf8PrimitivesSerializer<DateTime> TimestampSerializer =
        NatsUtf8PrimitivesSerializer<DateTime>.Default;

    private readonly INatsKVStore _store;
    private readonly string _cId;

    public MembershipReader(INatsKVStore store, string cId)
    {
        _store = store;
        _cId = cId;
    }

    public async Task<(MembershipDirectory dir, ulong revision)> ReadDirectory(CancellationToken token)
    {
        var key = MembershipKeys.DirectoryKey(_cId);
        var result = await _store.TryGetEntryAsync(key, 0, DirectorySerializer, token);
        if (!result.Success || result.Value.Value is null)
            throw new InvalidOperationException("Membership table not initialized");
        return (result.Value.Value, result.Value.Revision);
    }

    public async Task<MembershipTableData> ReadAll(CancellationToken token)
    {
        var (dir, revision) = await ReadDirectory(token);
        var members = await FetchAllMembers(dir, token);
        return new MembershipTableData(members, new TableVersion(dir.Version, revision.ToString()));
    }

    public async Task<MembershipTableData> ReadRow(SiloAddress key, CancellationToken token)
    {
        var (dir, revision) = await ReadDirectory(token);
        var version = new TableVersion(dir.Version, revision.ToString());

        var siloAddrStr = key.ToParsableString();
        var entry = dir.Silos.FirstOrDefault(s => s.SiloAddress == siloAddrStr);
        if (entry is null)
            return new MembershipTableData(new List<Tuple<MembershipEntry, string>>(), version);

        var member = await FetchMember(entry, token);
        var members = member is null
            ? new List<Tuple<MembershipEntry, string>>()
            : [member];
        return new MembershipTableData(members, version);
    }

    private async Task<List<Tuple<MembershipEntry, string>>> FetchAllMembers(
        MembershipDirectory dir, CancellationToken token)
    {
        var fetchTasks = dir.Silos.Select(s => FetchMember(s, token)).ToArray();
        var results = await Task.WhenAll(fetchTasks);

        var missing = results
            .Select((r, i) => (result: r, silo: dir.Silos[i]))
            .Where(x => x.result is null)
            .ToArray();

        if (missing.Length > 0)
        {
            var (retryDir, _) = await ReadDirectory(token);
            var retryTasks = missing
                .Select(m => RetryMember(retryDir, m.silo.SiloAddress, token))
                .ToArray();
            var retryResults = await Task.WhenAll(retryTasks);
            results = [.. results, .. retryResults];
        }

        return results
            .Where(r => r is not null)
            .Select(r => r!)
            .ToList();
    }

    private async Task<Tuple<MembershipEntry, string>?> FetchMember(
        DirectoryEntry entry, CancellationToken token)
    {
        var encodedAddr = entry.SiloAddress.ToNatsId();
        var blobTask = TryGetSiloBlob(encodedAddr, entry.EntryKey, token);
        var aliveTask = TryGetAliveTime(encodedAddr, token);
        await Task.WhenAll(blobTask, aliveTask);

        var blob = await blobTask;
        if (blob is null) return null;

        var aliveTime = await aliveTask;
        var memberEntry = MembershipConverter.ToMembershipEntry(blob, aliveTime);
        return Tuple.Create(memberEntry, entry.EntryKey);
    }

    private async Task<Tuple<MembershipEntry, string>?> RetryMember(
        MembershipDirectory retryDir, string siloAddress, CancellationToken token)
    {
        var retryEntry = retryDir.Silos.FirstOrDefault(s => s.SiloAddress == siloAddress);
        return retryEntry is null ? null : await FetchMember(retryEntry, token);
    }

    public async Task<MembershipSiloData?> TryGetSiloBlob(
        string encodedAddr, string entryKey, CancellationToken token)
    {
        var key = MembershipKeys.SiloBlobKey(_cId, encodedAddr, entryKey);
        var result = await _store.TryGetEntryAsync(key, 0, SiloSerializer, token);
        return result.Success ? result.Value.Value : null;
    }

    public async Task<DateTime?> TryGetAliveTime(string encodedAddr, CancellationToken token)
    {
        var key = MembershipKeys.AliveKey(_cId, encodedAddr);
        var result = await _store.TryGetEntryAsync(key, 0, TimestampSerializer, token);
        return result.Success ? result.Value.Value : null;
    }
}
