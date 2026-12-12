using K4os.Orleans.Clustering.NATS;
using K4os.Orleans.Clustering.NATS.Configuration;
using K4os.Orleans.Clustering.NATS.Internal;
using K4os.Orleans.NATS.Tests.Internal;
using Microsoft.Extensions.Options;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;
using NATS.Net;
using Orleans;
using Orleans.Configuration;
using Orleans.Runtime;
using System.Net;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class MembershipTableShould : IClassFixture<NatsConnectionFixture>
{
    private readonly INatsKVContext _kvContext;

    public MembershipTableShould(NatsConnectionFixture fixture)
    {
        var connection = fixture.Connection;
        var jsContext = connection.CreateJetStreamContext();
        _kvContext = jsContext.CreateKeyValueStoreContext();
    }

    private async Task<NatsMembershipTable> CreateTable(SiloAddress localSilo) =>
        await CreateTable(localSilo, Guid.NewGuid().ToString("N"));

    private async Task<NatsMembershipTable> CreateTable(
        SiloAddress localSilo, string serviceId, Action<NatsClusteringOptions>? configure = null)
    {
        var clusterOptions = Options.Create(new ClusterOptions { ServiceId = serviceId, ClusterId = "test" });
        var options = new NatsClusteringOptions();
        configure?.Invoke(options);
        var siloDetails = new TestLocalSiloDetails(localSilo);
        var table = new NatsMembershipTable(clusterOptions, options, siloDetails, _kvContext);
        await table.InitializeMembershipTable(true);
        return table;
    }

    private async Task<INatsKVStore> GetStore(string serviceId)
    {
        var bucketName = MembershipKeys.BucketName(serviceId);
        return await _kvContext.CreateOrUpdateStoreAsync(new NatsKVConfig(bucketName) {
            Storage = NatsKVStorageType.File,
            History = 1,
            LimitMarkerTTL = TimeSpan.FromMinutes(5),
        });
    }

    private static SiloAddress MakeSilo(int port) =>
        SiloAddress.New(new IPEndPoint(IPAddress.Loopback, port), 0);

    private static MembershipEntry MakeEntry(SiloAddress address, SiloStatus status) =>
        new MembershipEntry {
            SiloAddress = address,
            HostName = "localhost",
            SiloName = address.ToString(),
            Status = status,
            ProxyPort = 0,
            StartTime = DateTime.UtcNow,
            IAmAliveTime = DateTime.UtcNow,
        };

    [Fact]
    public async Task CreatesBucketAndDirectory()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var data = await table.ReadAll();
        Assert.Equal(0, data.Version.Version);
        Assert.Empty(data.Members);
    }

    [Fact]
    public async Task InitializeIsIdempotent()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        await table.InitializeMembershipTable(true);
    }

    [Fact]
    public async Task InsertRowSucceeds()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        var result = await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v0.Version);
        Assert.True(result);
        var all = await table.ReadAll();
        Assert.Single(all.Members);
    }

    [Fact]
    public async Task InsertRowReturnsFalseForDuplicateSilo()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        var result = await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v1.Version);
        Assert.False(result);
    }

    [Fact]
    public async Task InsertRowReturnsFalseOnStaleVersion()
    {
        var silo1 = MakeSilo(1001);
        var silo2 = MakeSilo(1002);
        var table = await CreateTable(silo1);
        var staleVersion = (await table.ReadAll()).Version;
        await table.InsertRow(MakeEntry(silo1, SiloStatus.Joining), staleVersion);
        var result = await table.InsertRow(MakeEntry(silo2, SiloStatus.Joining), staleVersion);
        Assert.False(result);
    }

    [Fact]
    public async Task ReadAllReturnsAllInsertedSilos()
    {
        var silo1 = MakeSilo(1001);
        var silo2 = MakeSilo(1002);
        var table = await CreateTable(silo1);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo1, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo2, SiloStatus.Joining), v1.Version);
        var all = await table.ReadAll();
        Assert.Equal(2, all.Members.Count);
        var addresses = all.Members.Select(m => m.Item1.SiloAddress).ToHashSet();
        Assert.Contains(silo1, addresses);
        Assert.Contains(silo2, addresses);
    }

    [Fact]
    public async Task ReadRowReturnsEntryForKnownSilo()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var row = await table.ReadRow(silo);
        Assert.Single(row.Members);
        Assert.Equal(silo, row.Members[0].Item1.SiloAddress);
    }

    [Fact]
    public async Task ReadRowReturnsEmptyForUnknownSilo()
    {
        var silo = MakeSilo(1001);
        var unknown = MakeSilo(1002);
        var table = await CreateTable(silo);
        var row = await table.ReadRow(unknown);
        Assert.Empty(row.Members);
    }

    [Fact]
    public async Task UpdateRowSucceedsWithCorrectEtag()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        var etag = v1.Members[0].Item2;
        var result = await table.UpdateRow(MakeEntry(silo, SiloStatus.Active), etag, v1.Version);
        Assert.True(result);
        var v2 = await table.ReadAll();
        Assert.Equal(SiloStatus.Active, v2.Members[0].Item1.Status);
    }

    [Fact]
    public async Task UpdateRowExpiresReplacedBlobShortlyAfter()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(
            silo, serviceId, o => o.SiloEntryRefreshInterval = TimeSpan.FromSeconds(2));
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        var etag = v1.Members[0].Item2;
        await table.UpdateRow(MakeEntry(silo, SiloStatus.Active), etag, v1.Version);

        var store = await GetStore(serviceId);
        var cId = MembershipKeys.ClusterPrefix("test");
        var oldKey = MembershipKeys.SiloBlobKey(cId, MembershipKeys.EncodeAddr(silo), etag);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && (await store.TryGetEntryAsync<byte[]>(oldKey)).Success)
            await Task.Delay(250);

        Assert.False((await store.TryGetEntryAsync<byte[]>(oldKey)).Success);
        Assert.Equal(SiloStatus.Active, (await table.ReadAll()).Members[0].Item1.Status);
    }

    [Fact]
    public async Task UpdateRowKeepsReplacedBlobReadableForStaleReaders()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        var etag = v1.Members[0].Item2;
        await table.UpdateRow(MakeEntry(silo, SiloStatus.Active), etag, v1.Version);

        // a reader holding the directory from before UpdateRow still resolves its snapshot: old etag -> old data
        var store = await GetStore(serviceId);
        var cId = MembershipKeys.ClusterPrefix("test");
        var oldKey = MembershipKeys.SiloBlobKey(cId, MembershipKeys.EncodeAddr(silo), etag);
        var old = await store.TryGetEntryAsync<byte[]>(oldKey);
        Assert.True(old.Success);
        await Task.Delay(1500); // well past any hard-delete race window, far below refresh interval
        Assert.True((await store.TryGetEntryAsync<byte[]>(oldKey)).Success);
    }

    [Fact]
    public async Task UpdateRowReturnsFalseOnWrongEtag()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        var result = await table.UpdateRow(MakeEntry(silo, SiloStatus.Active), "wrong-etag", v1.Version);
        Assert.False(result);
    }

    [Fact]
    public async Task UpdateRowReturnsFalseOnStaleTableVersion()
    {
        var silo1 = MakeSilo(1001);
        var silo2 = MakeSilo(1002);
        var silo3 = MakeSilo(1003);
        var table = await CreateTable(silo1);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo1, SiloStatus.Joining), v0.Version);
        var v1 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo2, SiloStatus.Joining), v1.Version);
        var v2 = await table.ReadAll();
        var etag1 = v2.Members.First(m => m.Item1.SiloAddress.Equals(silo1)).Item2;
        await table.InsertRow(MakeEntry(silo3, SiloStatus.Joining), v2.Version);
        var result = await table.UpdateRow(MakeEntry(silo1, SiloStatus.Active), etag1, v2.Version);
        Assert.False(result);
    }

    [Fact]
    public async Task UpdateRowReturnsFalseForAbsentSilo()
    {
        var silo = MakeSilo(1001);
        var absent = MakeSilo(1002);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        var result = await table.UpdateRow(MakeEntry(absent, SiloStatus.Active), "any-etag", v0.Version);
        Assert.False(result);
    }

    [Fact]
    public async Task UpdateIAmAliveReflectsInReadAll()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var aliveTime = new DateTime(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        var aliveEntry = MakeEntry(silo, SiloStatus.Active);
        aliveEntry.IAmAliveTime = aliveTime;
        await table.UpdateIAmAlive(aliveEntry);
        var all = await table.ReadAll();
        Assert.Equal(aliveTime, all.Members[0].Item1.IAmAliveTime);
    }

    [Fact]
    public async Task UpdateIAmAliveRecreatesDeletedAliveKey()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var entry = MakeEntry(silo, SiloStatus.Active);
        entry.IAmAliveTime = new DateTime(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        await table.UpdateIAmAlive(entry);

        var store = await GetStore(serviceId);
        var aliveKey = MembershipKeys.AliveKey("test".ToNatsId(), MembershipKeys.EncodeAddr(silo));
        await store.DeleteAsync(aliveKey);

        entry.IAmAliveTime = entry.IAmAliveTime.AddMinutes(5);
        await table.UpdateIAmAlive(entry);
        var all = await table.ReadAll();
        Assert.Equal(entry.IAmAliveTime, all.Members[0].Item1.IAmAliveTime);
    }

    [Fact]
    public async Task UpdateIAmAliveOverwritesAliveKeyChangedByOthers()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var entry = MakeEntry(silo, SiloStatus.Active);
        entry.IAmAliveTime = new DateTime(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);
        await table.UpdateIAmAlive(entry);

        var store = await GetStore(serviceId);
        var aliveKey = MembershipKeys.AliveKey("test".ToNatsId(), MembershipKeys.EncodeAddr(silo));
        await store.PutAsync(aliveKey, DateTime.UtcNow.AddYears(-1), NatsUtf8PrimitivesSerializer<DateTime>.Default);

        entry.IAmAliveTime = entry.IAmAliveTime.AddMinutes(5);
        await table.UpdateIAmAlive(entry);
        var all = await table.ReadAll();
        Assert.Equal(entry.IAmAliveTime, all.Members[0].Item1.IAmAliveTime);
    }

    [Fact]
    public async Task ReadAllDefaultsIAmAliveToStartTimeWhenNoAliveKey()
    {
        var silo = MakeSilo(1001);
        var table = await CreateTable(silo);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var all = await table.ReadAll();
        var member = all.Members[0].Item1;
        Assert.Equal(member.StartTime, member.IAmAliveTime);
    }

    [Fact]
    public async Task CleanupRemovesDefunctSilosFromDirectory()
    {
        var silo1 = MakeSilo(1001);
        var silo2 = MakeSilo(1002);
        var serviceId = Guid.NewGuid().ToString("N");
        var table1 = await CreateTable(silo1, serviceId);
        var table2 = await CreateTable(silo2, serviceId);
        var oldTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var entry1 = MakeEntry(silo1, SiloStatus.Dead);
        entry1.StartTime = oldTime;
        var v0 = await table1.ReadAll();
        await table1.InsertRow(entry1, v0.Version);
        var entry2 = MakeEntry(silo2, SiloStatus.Dead);
        entry2.StartTime = oldTime;
        var v1 = await table1.ReadAll();
        await table1.InsertRow(entry2, v1.Version);
        var alive1 = MakeEntry(silo1, SiloStatus.Dead);
        alive1.IAmAliveTime = oldTime;
        await table1.UpdateIAmAlive(alive1);
        var alive2 = MakeEntry(silo2, SiloStatus.Dead);
        alive2.IAmAliveTime = oldTime;
        await table2.UpdateIAmAlive(alive2);
        await table1.CleanupDefunctSiloEntries(DateTimeOffset.UtcNow);
        var all = await table1.ReadAll();
        Assert.Empty(all.Members);
    }

    [Fact]
    public async Task CleanupKeepsActiveSilos()
    {
        var activeSilo = MakeSilo(1001);
        var defunctSilo = MakeSilo(1002);
        var serviceId = Guid.NewGuid().ToString("N");
        var tableActive = await CreateTable(activeSilo, serviceId);
        var tableDefunct = await CreateTable(defunctSilo, serviceId);
        var oldTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var v0 = await tableActive.ReadAll();
        await tableActive.InsertRow(MakeEntry(activeSilo, SiloStatus.Active), v0.Version);
        var defunctEntry = MakeEntry(defunctSilo, SiloStatus.Dead);
        defunctEntry.StartTime = oldTime;
        var v1 = await tableActive.ReadAll();
        await tableActive.InsertRow(defunctEntry, v1.Version);
        var defunctAlive = MakeEntry(defunctSilo, SiloStatus.Dead);
        defunctAlive.IAmAliveTime = oldTime;
        await tableDefunct.UpdateIAmAlive(defunctAlive);
        await tableActive.CleanupDefunctSiloEntries(DateTimeOffset.UtcNow);
        var all = await tableActive.ReadAll();
        Assert.Single(all.Members);
        Assert.Equal(activeSilo, all.Members[0].Item1.SiloAddress);
    }

    [Fact]
    public async Task CleanupDeletesGuidBlobsForDefunctSilo()
    {
        var defunctSilo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(defunctSilo, serviceId);
        var oldTime = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var entry = MakeEntry(defunctSilo, SiloStatus.Dead);
        entry.StartTime = oldTime;
        var v0 = await table.ReadAll();
        await table.InsertRow(entry, v0.Version);
        var aliveEntry = MakeEntry(defunctSilo, SiloStatus.Dead);
        aliveEntry.IAmAliveTime = oldTime;
        await table.UpdateIAmAlive(aliveEntry);
        await table.CleanupDefunctSiloEntries(DateTimeOffset.UtcNow);
        var store = await GetStore(serviceId);
        var cId = MembershipKeys.ClusterPrefix("test");
        var encodedAddr = MembershipKeys.EncodeAddr(defunctSilo);
        var blobPrefix = $"{MembershipKeys.SiloKeyPrefix(cId, encodedAddr)}.>";
        var keys = new List<string>();
        await foreach (var key in store.GetKeysAsync([blobPrefix]))
            keys.Add(key);
        Assert.Empty(keys);
    }

    [Fact]
    public async Task CleanupRemovesDirectoryEntryWithMissingBlob()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);

        var store = await GetStore(serviceId);
        var cId = MembershipKeys.ClusterPrefix("test");
        var blobPrefix = $"{MembershipKeys.SiloKeyPrefix(cId, MembershipKeys.EncodeAddr(silo))}.>";
        await foreach (var key in store.GetKeysAsync([blobPrefix]))
            await store.DeleteAsync(key);

        await table.CleanupDefunctSiloEntries(DateTimeOffset.UtcNow.AddMinutes(1));

        var v1 = await table.ReadAll();
        Assert.True(await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v1.Version));
    }

    [Fact]
    public async Task CleanupKeepsFreshDirectoryEntryWithMissingBlob()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);

        var store = await GetStore(serviceId);
        var cId = MembershipKeys.ClusterPrefix("test");
        var blobPrefix = $"{MembershipKeys.SiloKeyPrefix(cId, MembershipKeys.EncodeAddr(silo))}.>";
        await foreach (var key in store.GetKeysAsync([blobPrefix]))
            await store.DeleteAsync(key);

        await table.CleanupDefunctSiloEntries(DateTimeOffset.UtcNow.AddMinutes(-1));

        var v1 = await table.ReadAll();
        Assert.False(await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v1.Version));
    }

    private async Task<List<string>> KeysOf(string serviceId, SiloAddress silo)
    {
        var store = await GetStore(serviceId);
        var prefix = $"{MembershipKeys.SiloKeyPrefix(MembershipKeys.ClusterPrefix("test"), MembershipKeys.EncodeAddr(silo))}.>";
        var keys = new List<string>();
        await foreach (var key in store.GetKeysAsync([prefix])) keys.Add(key);
        return keys;
    }

    private async Task<NatsKVEntry<byte[]>> RawEntry(string serviceId, string key)
    {
        var store = await GetStore(serviceId);
        var result = await store.TryGetEntryAsync<byte[]>(key);
        Assert.True(result.Success, $"key {key} not found");
        return result.Value;
    }

    private async Task<bool> Exists(string serviceId, string key) =>
        (await (await GetStore(serviceId)).TryGetEntryAsync<byte[]>(key)).Success;

    private async Task<bool> WaitUntilGone(string serviceId, string key, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!await Exists(serviceId, key)) return true;
            await Task.Delay(250);
        }
        return !await Exists(serviceId, key);
    }

    private sealed class FakeLifecycle: ISiloLifecycle
    {
        private readonly List<ILifecycleObserver> _observers = new();
        public int HighestCompletedStage => 0;
        public int LowestStoppedStage => 0;

        public IDisposable Subscribe(string observerName, int stage, ILifecycleObserver observer)
        {
            _observers.Add(observer);
            return new Nothing();
        }

        public async Task Start() { foreach (var o in _observers) await o.OnStart(CancellationToken.None); }
        public async Task Stop() { foreach (var o in _observers) await o.OnStop(CancellationToken.None); }
        private sealed class Nothing: IDisposable { public void Dispose() { } }
    }

    [Fact]
    public async Task UpdateIAmAliveKeyExpiresAfterTtl()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId, o => o.AliveKeyTtl = TimeSpan.FromSeconds(1));
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        await table.UpdateIAmAlive(MakeEntry(silo, SiloStatus.Active));

        var aliveKey = MembershipKeys.AliveKey(MembershipKeys.ClusterPrefix("test"), MembershipKeys.EncodeAddr(silo));
        Assert.True(await Exists(serviceId, aliveKey));
        Assert.True(await WaitUntilGone(serviceId, aliveKey, TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public async Task UpdateIAmAliveLeavesDirectoryAndSiloBlobUntouched()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var etag = (await table.ReadAll()).Members[0].Item2;

        var cId = MembershipKeys.ClusterPrefix("test");
        var dirKey = MembershipKeys.DirectoryKey(cId);
        var blobKey = MembershipKeys.SiloBlobKey(cId, MembershipKeys.EncodeAddr(silo), etag);
        var dirBefore = await RawEntry(serviceId, dirKey);
        var blobBefore = await RawEntry(serviceId, blobKey);

        for (var i = 0; i < 3; i++) await table.UpdateIAmAlive(MakeEntry(silo, SiloStatus.Active));

        Assert.Equal(dirBefore.Revision, (await RawEntry(serviceId, dirKey)).Revision);
        Assert.Equal(blobBefore.Revision, (await RawEntry(serviceId, blobKey)).Revision);
    }

    [Fact]
    public async Task NotStoreIAmAliveTimeInSiloBlob()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        var etag = (await table.ReadAll()).Members[0].Item2;

        var cId = MembershipKeys.ClusterPrefix("test");
        var blobKey = MembershipKeys.SiloBlobKey(cId, MembershipKeys.EncodeAddr(silo), etag);
        var json = System.Text.Encoding.UTF8.GetString((await RawEntry(serviceId, blobKey)).Value!);

        Assert.DoesNotContain("IAmAlive", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("StartTime", json);
    }

    [Fact]
    public async Task LeaveNoBlobBehindWhenInsertLosesDirectoryRace()
    {
        var silo1 = MakeSilo(1001);
        var silo2 = MakeSilo(1002);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo1, serviceId);
        var stale = (await table.ReadAll()).Version;
        await table.InsertRow(MakeEntry(silo1, SiloStatus.Joining), stale);

        Assert.False(await table.InsertRow(MakeEntry(silo2, SiloStatus.Joining), stale));

        Assert.Empty(await KeysOf(serviceId, silo2));
    }

    [Fact]
    public async Task LeaveNoExtraBlobBehindWhenInsertingDuplicate()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), (await table.ReadAll()).Version);

        Assert.False(await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), (await table.ReadAll()).Version));

        Assert.Single(await KeysOf(serviceId, silo));
    }

    [Fact]
    public async Task ExpireSiloBlobWhenNotRefreshed()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId, o => o.SiloEntryTtl = TimeSpan.FromSeconds(2));
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), (await table.ReadAll()).Version);
        var etag = (await table.ReadAll()).Members[0].Item2;

        var blobKey = MembershipKeys.SiloBlobKey(
            MembershipKeys.ClusterPrefix("test"), MembershipKeys.EncodeAddr(silo), etag);

        Assert.True(await WaitUntilGone(serviceId, blobKey, TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public async Task KeepLocalSiloBlobAliveWithRefreshLoop()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId, o => {
            o.SiloEntryTtl = TimeSpan.FromSeconds(3);
            o.SiloEntryRefreshInterval = TimeSpan.FromSeconds(1);
        });
        var lifecycle = new FakeLifecycle();
        table.Participate(lifecycle);
        await lifecycle.Start();
        try
        {
            await table.InsertRow(MakeEntry(silo, SiloStatus.Active), (await table.ReadAll()).Version);
            var etag = (await table.ReadAll()).Members[0].Item2;
            var blobKey = MembershipKeys.SiloBlobKey(
                MembershipKeys.ClusterPrefix("test"), MembershipKeys.EncodeAddr(silo), etag);

            await Task.Delay(TimeSpan.FromSeconds(7)); // more than twice the TTL

            Assert.True(await Exists(serviceId, blobKey));
            Assert.Single((await table.ReadAll()).Members);
        }
        finally
        {
            await lifecycle.Stop();
        }
    }

    [Fact]
    public async Task KeepRefreshingLocalSiloBlobAfterUpdateRow()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId, o => {
            o.SiloEntryTtl = TimeSpan.FromSeconds(3);
            o.SiloEntryRefreshInterval = TimeSpan.FromSeconds(1);
        });
        var lifecycle = new FakeLifecycle();
        table.Participate(lifecycle);
        await lifecycle.Start();
        try
        {
            await table.InsertRow(MakeEntry(silo, SiloStatus.Joining), (await table.ReadAll()).Version);
            for (var i = 0; i < 4; i++)
            {
                var snapshot = await table.ReadAll();
                Assert.True(await table.UpdateRow(
                    MakeEntry(silo, SiloStatus.Active), snapshot.Members[0].Item2, snapshot.Version));
                await Task.Delay(700);
            }

            await Task.Delay(TimeSpan.FromSeconds(6)); // current blob must survive past its TTL

            Assert.Single((await table.ReadAll()).Members);
        }
        finally
        {
            await lifecycle.Stop();
        }
    }

    [Fact]
    public async Task DeleteEntriesRemovesAllClusterKeys()
    {
        var silo = MakeSilo(1001);
        var serviceId = Guid.NewGuid().ToString("N");
        var table = await CreateTable(silo, serviceId);
        var v0 = await table.ReadAll();
        await table.InsertRow(MakeEntry(silo, SiloStatus.Active), v0.Version);
        await table.DeleteMembershipTableEntries("test");
        var store = await GetStore(serviceId);
        var cId = MembershipKeys.ClusterPrefix("test");
        var keys = new List<string>();
        await foreach (var key in store.GetKeysAsync([$"{cId}.>"]))
            keys.Add(key);
        Assert.Empty(keys);
    }
}
