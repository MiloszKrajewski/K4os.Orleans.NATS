using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Clustering.NATS.Internal;
using K4os.Orleans.NATS;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.KeyValueStore;
using Orleans.Configuration;

namespace K4os.Orleans.Clustering.NATS;

/// <summary>Orleans membership table stored in NATS KV bucket.</summary>
/// <remarks>Requires NATS Server 2.11+ (per-key TTL). Bucket keeps a single revision per key.</remarks>
public partial class NatsMembershipTable: IMembershipTable, ILifecycleParticipant<ISiloLifecycle>, IDisposable
{
    private readonly INatsKVContext _kvContext;
    private readonly string _serviceId;
    private readonly string _clusterId;
    private readonly NatsClusteringOptions _options;
    private readonly ILocalSiloDetails _localSiloDetails;
    private readonly string _bucketName;
    private readonly string _cId;
    private readonly ILogger _logger;

    // Store and reader are one immutable pair, so they can never point at different instances.
    private sealed record Connection(INatsKVStore Store, MembershipReader Reader);

    private readonly Lock _connectionLock = new();
    private Task<Connection>? _connectionTask; // guarded by _connectionLock

    // REVIEW: cancelled only by Dispose, NOT by Close(): Orleans writes the silo's final statuses (ShuttingDown,
    // Dead) after this participant's stop stage, and those calls must still work.
    private readonly CancellationTokenSource _lifetimeCts = new();
    // REVIEW: _refreshCts and _refreshTask replaced by one Supervisor: Close() stops it (StopAsync), Dispose()
    // stops it too, and it restarts the loop (with a log) if the loop dies from an unexpected exception.
    private Supervisor? _refresh;
    private int _disposed;

    private readonly Lock _sync = new();
    private string? _myGuid;
    private MembershipSiloData? _myData;
    private ulong _myGuidRevision;

    /// <summary>Creates membership table.</summary>
    /// <param name="clusterOptions">Cluster options.</param>
    /// <param name="options">Clustering options.</param>
    /// <param name="localSiloDetails">Details of local silo.</param>
    /// <param name="kvContext">Optional KV context, used when options do not provide a connector.</param>
    /// <param name="logger">Optional logger.</param>
    public NatsMembershipTable(
        IOptions<ClusterOptions> clusterOptions,
        NatsClusteringOptions options,
        ILocalSiloDetails localSiloDetails,
        INatsKVContext? kvContext = null,
        ILogger<NatsMembershipTable>? logger = null)
    {
        _logger = logger ?? NullLogger<NatsMembershipTable>.Instance;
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

    /// <inheritdoc/>
    public void Participate(ISiloLifecycle lifecycle) =>
        lifecycle.Subscribe(
            OptionFormattingUtilities.Name<NatsMembershipTable>(_clusterId),
            ServiceLifecycleStage.ApplicationServices,
            Init, Close);

    private async Task Init(CancellationToken token = default)
    {
        await Connect(token);
        _refresh = Supervisor.Create(OnRefreshRestart, RefreshLoop, _lifetimeCts.Token).Start();
    }

    private async Task Close(CancellationToken token = default)
    {
        // REVIEW: stops the refresh loop only, table operations must keep working: Orleans writes the silo's
        // final statuses after this stage (see _lifetimeCts).
        if (_refresh is { } refresh) await refresh.StopAsync().WaitAsync(token);
    }

    /// <summary>Stops background refresh.</summary>
    public void Dispose()
    {
        // DI may call this once per registration (same instance is registered under several service types)
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _refresh?.Dispose();
        _lifetimeCts.Cancel();
        _lifetimeCts.Dispose();
    }

    // Single shared initialization, running on _lifetimeCts.Token; callers wait on it with their own token.
    // A faulted or canceled attempt is replaced by a new one on the next call (no retry loop here).
    private Task<Connection> Connect(CancellationToken token)
    {
        // fast path (almost always): already connected, no lock, no allocation
        if (_connectionTask is { IsCompletedSuccessfully: true } done) 
            return done;

        lock (_connectionLock)
        {
            if (_connectionTask is null or { IsFaulted: true } or { IsCanceled: true })
                _connectionTask = CreateConnection(_lifetimeCts.Token);
            return _connectionTask.WaitAsync(token);
        }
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

    private async Task RefreshLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await Task.Delay(_options.SiloEntryRefreshInterval, token);
            await TryRefreshMyBlob(token);
        }
    }

    private void OnRefreshRestart(Exception error) => LogRefreshLoopRestarted(error);

    private async Task TryRefreshMyBlob(CancellationToken token)
    {
        // REVIEW: S4 bug was here: this snapshot can go stale during the network call below (see UpdateMyRevision)
        var (myGuid, myData, myRevision) = GetMySiloState();
        if (myGuid is null || myData is null) return;

        var c = await Connect(token);
        var encodedAddr = MembershipKeys.EncodeAddr(_localSiloDetails.SiloAddress);
        var blobKey = MembershipKeys.SiloBlobKey(_cId, encodedAddr, myGuid);
        var result = await c.Store.TryUpdateAsync(
            blobKey, myData, myRevision, _options.SiloEntryTtl, MembershipSerializers.Silo, token);

        if (result.Success) UpdateMyRevision(myGuid, result.Value);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Thrown when bucket does not support per-key TTL.</exception>
    public async Task InitializeMembershipTable(bool tryInitTableVersion)
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);

        if (!tryInitTableVersion) return;

        var dirKey = MembershipKeys.DirectoryKey(_cId);
        var initial = new MembershipDirectory(0, []);
        await c.Store.TryCreateAsync(dirKey, initial, MembershipSerializers.Directory, token);
    }

    /// <inheritdoc/>
    public async Task<MembershipTableData> ReadAll()
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);
        return await c.Reader.ReadAll(token);
    }

    /// <inheritdoc/>
    public async Task<MembershipTableData> ReadRow(SiloAddress key)
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);
        return await c.Reader.ReadRow(key, token);
    }

    /// <inheritdoc/>
    public async Task<bool> InsertRow(MembershipEntry entry, TableVersion tableVersion)
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);

        var blob = await TryWriteNewBlob(c, entry, token);
        if (blob is null) return false;

        if (!await TryAddToDirectory(c, entry, blob, tableVersion, token))
        {
            await TryDeleteKey(c, blob.Key, token);
            return false;
        }

        RememberIfLocal(entry, blob);
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> UpdateRow(MembershipEntry entry, string etag, TableVersion tableVersion)
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);

        var (dir, revision) = await c.Reader.ReadDirectory(token);
        if (!IsExpectedRevision(revision, tableVersion)) return false;

        var siloAddress = entry.SiloAddress.ToParsableString();
        var existing = FindSilo(dir, siloAddress);
        if (existing is null || existing.EntryKey != etag) return false;

        var blob = await TryWriteNewBlob(c, entry, token);
        if (blob is null) return false;

        var silos = ReplaceSilo(dir, siloAddress, blob.Guid);
        if (!await TryCommitDirectory(c, dir, silos, revision, token))
        {
            await TryDeleteKey(c, blob.Key, token);
            return false;
        }

        _ = ExpireSiloBlob(c, SiloBlobKeyOf(entry.SiloAddress, existing.EntryKey), token);
        RememberIfLocal(entry, blob);
        return true;
    }

    private async Task<bool> TryAddToDirectory(
        Connection c, MembershipEntry entry, NewBlob blob, TableVersion tableVersion, CancellationToken token)
    {
        var (dir, revision) = await c.Reader.ReadDirectory(token);
        var siloAddress = entry.SiloAddress.ToParsableString();
        if (!IsExpectedRevision(revision, tableVersion) || FindSilo(dir, siloAddress) is not null) return false;

        var silos = new List<DirectoryEntry>(dir.Silos) { new(siloAddress, blob.Guid, DateTime.UtcNow) };
        return await TryCommitDirectory(c, dir, silos, revision, token);
    }

    private async Task<NewBlob?> TryWriteNewBlob(Connection c, MembershipEntry entry, CancellationToken token)
    {
        var guid = Url64.EncodeGuid(Guid.NewGuid());
        var key = SiloBlobKeyOf(entry.SiloAddress, guid);
        var data = MembershipConverter.ToSiloData(entry);
        var result = await c.Store.TryCreateAsync(key, data, _options.SiloEntryTtl, MembershipSerializers.Silo, token);
        return result.Success ? new NewBlob(guid, key, data, result.Value) : null;
    }

    private async Task<bool> TryCommitDirectory(
        Connection c, MembershipDirectory dir, List<DirectoryEntry> silos, ulong revision, CancellationToken token)
    {
        var newDir = new MembershipDirectory(dir.Version + 1, silos);
        return (await TryUpdateDirectory(c, newDir, revision, token)).HasValue;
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
        var token = _lifetimeCts.Token;
        var c = await Connect(token);
        var encodedAddr = MembershipKeys.EncodeAddr(_localSiloDetails.SiloAddress);
        var aliveKey = MembershipKeys.AliveKey(_cId, encodedAddr);
        // REVIEW: PutWithTtl moved to StoreExtensions.PutAsync
        await c.Store.PutAsync(aliveKey, entry.IAmAliveTime, _options.AliveKeyTtl, MembershipSerializers.Timestamp, token);
    }

    /// <inheritdoc/>
    public async Task CleanupDefunctSiloEntries(DateTimeOffset beforeDate)
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);

        // REVIEW: (answers your CLAUDE comment) no retry loop: Orleans does not expect one, MembershipTableCleanupAgent
        // calls this periodically and treats an exception as "log error, try again next period". Losing the CAS
        // to a concurrent directory write is ordinary contention, so it just returns and the next cycle redoes it.
        // This also removes MaxCleanupAttempts and the InvalidOperationException added earlier (spec needs a touch-up).
        var (dir, revision) = await c.Reader.ReadDirectory(token);
        var defunctAddresses = await FindDefunctAddresses(c, dir, beforeDate, token);
        if (defunctAddresses.Count == 0) return;

        if (!await TryRemoveFromDirectory(c, dir, defunctAddresses, revision, token)) return;

        foreach (var addr in defunctAddresses)
            await SweepSiloKeys(c, addr.ToNatsId(), token);
    }

    private async Task<HashSet<string>> FindDefunctAddresses(
        Connection c, MembershipDirectory dir, DateTimeOffset beforeDate, CancellationToken token)
    {
        var siloInfos = await FetchSiloInfos(c, dir, token);
        return siloInfos
            .Where(s => IsDefunct(s, beforeDate))
            .Select(s => s.SiloAddress)
            .ToHashSet();
    }

    private async Task<bool> TryRemoveFromDirectory(
        Connection c, MembershipDirectory dir, HashSet<string> addresses, ulong revision, CancellationToken token)
    {
        var cleanSilos = dir.Silos.Where(s => !addresses.Contains(s.SiloAddress)).ToList();
        return await TryCommitDirectory(c, dir, cleanSilos, revision, token);
    }

    private async Task<List<(string SiloAddress, SiloStatus Status, DateTime EffectiveAliveTime)>>
        FetchSiloInfos(Connection c, MembershipDirectory dir, CancellationToken token)
    {
        var tasks = dir.Silos.Select(s => FetchSiloInfo(c, s, token)).ToArray();
        var results = await Task.WhenAll(tasks);
        return results.ToList();
    }

    private async Task<(string SiloAddress, SiloStatus Status, DateTime EffectiveAliveTime)>
        FetchSiloInfo(Connection c, DirectoryEntry entry, CancellationToken token)
    {
        var encodedAddr = entry.SiloAddress.ToNatsId();
        // REVIEW: private wrappers TryGetSiloBlob/TryGetAliveTime (pure delegation to Reader) were removed.
        var blobTask = c.Reader.TryGetSiloBlob(encodedAddr, entry.EntryKey, token);
        var aliveTask = c.Reader.TryGetAliveTime(encodedAddr, token);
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

    private async Task SweepSiloKeys(Connection c, string encodedAddr, CancellationToken token)
    {
        var aliveKey = MembershipKeys.AliveKey(_cId, encodedAddr);
        await TryDeleteKey(c, aliveKey, token);

        var blobPrefix = $"{MembershipKeys.SiloKeyPrefix(_cId, encodedAddr)}.>";
        var blobKeys = new List<string>();
        await foreach (var key in c.Store.GetKeysAsync([blobPrefix], cancellationToken: token))
            blobKeys.Add(key);
        foreach (var key in blobKeys)
            await TryDeleteKey(c, key, token);
    }

    /// <inheritdoc/>
    public async Task DeleteMembershipTableEntries(string clusterId)
    {
        var token = _lifetimeCts.Token;
        var c = await Connect(token);

        var cId = MembershipKeys.ClusterPrefix(clusterId);
        var clusterPrefix = $"{cId}.>";
        var keys = new List<string>();
        await foreach (var key in c.Store.GetKeysAsync([clusterPrefix], cancellationToken: token))
            keys.Add(key);
        foreach (var key in keys)
            await TryDeleteKey(c, key, token);
    }

    private async Task<ulong?> TryUpdateDirectory(
        Connection c, MembershipDirectory newDir, ulong revision, CancellationToken token)
    {
        var key = MembershipKeys.DirectoryKey(_cId);
        var result = await c.Store.TryUpdateAsync(key, newDir, revision, MembershipSerializers.Directory, token);
        return result.Success ? result.Value : null;
    }

    /// <summary>
    /// Replaced blob is not deleted immediately: readers holding a stale directory may still be about to read it.
    /// Instead its TTL is shortened to the refresh interval: a blob not refreshed for that long is not current anyway.
    /// </summary>
    private async Task ExpireSiloBlob(Connection c, string key, CancellationToken token)
    {
        var current = await c.Store.TryGetEntryAsync(key, 0, MembershipSerializers.Silo, token);
        if (!current.Success || current.Value.Value is null) return;
        await c.Store.TryUpdateAsync(
            key, current.Value.Value, current.Value.Revision, _options.SiloEntryRefreshInterval, MembershipSerializers.Silo, token);
    }

    private async Task TryDeleteKey(Connection c, string key, CancellationToken token)
    {
        await c.Store.TryDeleteAsync(key, new NatsKVDeleteOpts { Revision = 0 }, token);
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
