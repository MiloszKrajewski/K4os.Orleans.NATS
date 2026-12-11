using K4os.Orleans.GrainDirectory.NATS.Internal;
using Orleans.Runtime;
using Xunit;

namespace K4os.Orleans.NATS.Tests.Directory;

public class DirectoryJanitorShould: DirectoryTestBase
{
    public DirectoryJanitorShould(NatsConnectionFixture fixture): base(fixture) { }

    private static string Id(SiloAddress silo) => DirectoryKeys.EncodeSilo(silo);

    private async Task<(DirectoryStore store, DirectoryOperations ops)> Create()
    {
        var store = await OpenStore();
        return (store, new DirectoryOperations(store));
    }

    private static Func<SiloAddress, SiloStatus> Statuses(Dictionary<SiloAddress, SiloStatus> map) =>
        silo => map.GetValueOrDefault(silo, SiloStatus.None);

    [Fact]
    public async Task RemoveEntriesOfReportedDeadSiloOnly()
    {
        var (store, ops) = await Create();
        var (dead, alive) = (Silo(1), Silo(2));
        var g1 = Address("g1", dead);
        var g2 = Address("g2", dead);
        var g3 = Address("g3", alive);
        foreach (var a in new[] { g1, g2, g3 }) await ops.Register(a, Token);
        await ops.UnregisterSilos([dead], Token);

        var janitor = Janitor(store, _ => SiloStatus.Active);
        Assert.True(await janitor.SweepOne(Token));

        Assert.Null(await ops.Lookup(g1.GrainId, Token));
        Assert.Null(await ops.Lookup(g2.GrainId, Token));
        Assert.Equal(g3, await ops.Lookup(g3.GrainId, Token));
        Assert.Empty(await store.Keys(DirectoryKeys.AllTombstones, Token));
        Assert.Empty(await store.Keys(DirectoryKeys.IndexOf(Id(dead)), Token));
        Assert.DoesNotContain(DirectoryKeys.Registry(Id(dead)), await store.Keys(DirectoryKeys.AllRegistry, Token));
    }

    [Fact]
    public async Task KeepGrainReRegisteredElsewhere()
    {
        var (store, ops) = await Create();
        var (dead, other) = (Silo(1), Silo(2));
        var old = Address("g", dead);
        await ops.Register(old, Token);
        await ops.Unregister(old, Token);
        var moved = old.WithSilo(other);
        await ops.Register(moved, Token);
        // index of the dead silo was left behind (crash between the two steps of unregister)
        await store.PutAddress(DirectoryKeys.Index(Id(dead), DirectoryKeys.EncodeGrain(old.GrainId)), old, Token);
        await ops.UnregisterSilos([dead], Token);

        await Janitor(store, _ => SiloStatus.Active).SweepOne(Token);

        Assert.Equal(moved, await ops.Lookup(old.GrainId, Token));
    }

    [Fact]
    public async Task FinishInterruptedSweep()
    {
        var (store, ops) = await Create();
        var dead = Silo(1);
        var g = Enumerable.Range(0, 5).Select(i => Address($"g{i}", dead)).ToList();
        foreach (var a in g) await ops.Register(a, Token);
        await ops.UnregisterSilos([dead], Token);
        var janitor = Janitor(store, _ => SiloStatus.Active);

        // interrupted sweep: entry 0 fully removed, entry 1 lost its primary only
        var grain = (GrainAddress a) => DirectoryKeys.EncodeGrain(a.GrainId);
        await store.Delete(DirectoryKeys.Primary(grain(g[0])), Token);
        await store.Delete(DirectoryKeys.Index(Id(dead), grain(g[0])), Token);
        await store.Delete(DirectoryKeys.Primary(grain(g[1])), Token);
        await janitor.Sweep(Id(dead), Token);

        foreach (var a in g) Assert.Null(await ops.Lookup(a.GrainId, Token));
        Assert.Empty(await store.Keys(DirectoryKeys.IndexOf(Id(dead)), Token));
        Assert.Empty(await store.Keys(DirectoryKeys.AllTombstones, Token));
    }

    [Fact]
    public async Task NotTouchLiveSilo()
    {
        var (store, ops) = await Create();
        var alive = Silo(1);
        var g = Address("g", alive);
        await ops.Register(g, Token);
        var janitor = Janitor(store, _ => SiloStatus.Active);

        await janitor.Discover(Token);
        await janitor.Discover(Token);

        Assert.Equal(g, await ops.Lookup(g.GrainId, Token));
        Assert.Empty(await store.Keys(DirectoryKeys.AllTombstones, Token));
    }

    [Fact]
    public async Task FindDeadSiloNobodyReported()
    {
        var (store, ops) = await Create();
        var dead = Silo(1);
        var g = Address("g", dead);
        await ops.Register(g, Token);
        var janitor = Janitor(store, Statuses(new() { [dead] = SiloStatus.Dead }));

        await janitor.Discover(Token);
        await janitor.SweepOne(Token);

        Assert.Null(await ops.Lookup(g.GrainId, Token));
    }

    [Fact]
    public async Task WaitForSecondRunBeforeTombstoningUnknownSilo()
    {
        var (store, ops) = await Create();
        var unknown = Silo(1);
        var g = Address("g", unknown);
        await ops.Register(g, Token);
        var janitor = Janitor(store, _ => SiloStatus.None);

        await janitor.Discover(Token);
        Assert.Empty(await store.Keys(DirectoryKeys.AllTombstones, Token));

        await janitor.Discover(Token);
        Assert.Single(await store.Keys(DirectoryKeys.AllTombstones, Token));
    }

    [Fact]
    public async Task ForgetUnknownSiloThatAppearsInMembership()
    {
        var (store, ops) = await Create();
        var silo = Silo(1);
        await ops.Register(Address("g", silo), Token);
        var map = new Dictionary<SiloAddress, SiloStatus>();

        await Janitor(store, Statuses(map)).Discover(Token); // unknown
        map[silo] = SiloStatus.Active;
        await Janitor(store, Statuses(map)).Discover(Token); // seen
        map.Clear();
        await Janitor(store, Statuses(map)).Discover(Token); // unknown again, first time

        Assert.Empty(await store.Keys(DirectoryKeys.AllTombstones, Token));
    }

    [Fact]
    public async Task RepairMissingRegistryEntry()
    {
        var (store, ops) = await Create();
        var silo = Silo(1);
        await ops.Register(Address("g", silo), Token);
        await store.Delete(DirectoryKeys.Registry(Id(silo)), Token);

        await Janitor(store, _ => SiloStatus.Active).FullScan(Token);

        Assert.Equal([DirectoryKeys.Registry(Id(silo))], await store.Keys(DirectoryKeys.AllRegistry, Token));
    }

    [Fact]
    public async Task LetOnlyOneJanitorSweepTheSameSilo()
    {
        var (store, ops) = await Create();
        var dead = Silo(1);
        await ops.Register(Address("g", dead), Token);
        await ops.UnregisterSilos([dead], Token);
        var lease = await StoreLease.TryAcquire(
            store.Store, DirectoryKeys.SweepLease(Id(dead)), TimeSpan.FromSeconds(30), Token);
        Assert.NotNull(lease);

        Assert.False(await Janitor(store, _ => SiloStatus.Active).SweepOne(Token));
    }

    [Fact]
    public async Task TakeOverScanOfCrashedWorker()
    {
        var (store, _) = await Create();
        var crashed = await StoreLease.TryAcquire(
            store.Store, DirectoryKeys.DiscoveryLease, TimeSpan.FromSeconds(1), Token);
        Assert.NotNull(crashed);
        var janitor = Janitor(store, _ => SiloStatus.Active);

        Assert.False(await janitor.RunDiscovery(Token));
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.True(await janitor.RunDiscovery(Token));
    }

    [Fact]
    public async Task NotRepeatCompletedScanBeforeCooldownEnds()
    {
        var (store, _) = await Create();
        var janitor = Janitor(store, _ => SiloStatus.Active);
        Assert.True(await janitor.RunFullScan(Token));
        Assert.False(await janitor.RunFullScan(Token));
    }
}
