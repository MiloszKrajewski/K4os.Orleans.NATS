using K4os.Orleans.GrainDirectory.NATS.Internal;
using Orleans.Runtime;
using Xunit;

namespace K4os.Orleans.NATS.Tests.Directory;

public class GrainDirectoryShould: DirectoryTestBase
{
    public GrainDirectoryShould(NatsConnectionFixture fixture): base(fixture) { }

    private async Task<(DirectoryStore store, DirectoryOperations ops)> Create()
    {
        var store = await OpenStore();
        return (store, new DirectoryOperations(store));
    }

    [Fact]
    public async Task RegisterAndLookup()
    {
        var (_, ops) = await Create();
        var a1 = Address("g", Silo(1));
        Assert.Equal(a1, await ops.Register(a1, Token));
        Assert.Equal(a1, await ops.Lookup(a1.GrainId, Token));
    }

    [Fact]
    public async Task ReturnNothingForUnknownGrain()
    {
        var (_, ops) = await Create();
        Assert.Null(await ops.Lookup(GrainId.Create("test", "nobody"), Token));
    }

    [Fact]
    public async Task KeepFirstRegistration()
    {
        var (_, ops) = await Create();
        var a1 = Address("g", Silo(1));
        var b1 = a1.WithSilo(Silo(2));
        await ops.Register(a1, Token);
        Assert.Equal(a1, await ops.Register(b1, Token));
        Assert.Equal(a1, await ops.Lookup(a1.GrainId, Token));
    }

    [Fact]
    public async Task AllowExactlyOneWinnerOfConcurrentRegistration()
    {
        var (store, ops) = await Create();
        var grain = GrainId.Create("test", "race");
        var candidates = Enumerable.Range(1, 8)
            .Select(i => new GrainAddress { GrainId = grain, ActivationId = ActivationId.NewId(), SiloAddress = Silo(i) })
            .ToList();
        var results = await Task.WhenAll(candidates.Select(c => ops.Register(c, Token)));
        Assert.Single(results.Distinct());
        Assert.Contains(results[0], candidates);
        var indexes = await store.Keys(DirectoryKeys.AllIndexes, Token);
        Assert.Single(indexes); // losers cleaned up their index entries
    }

    [Fact]
    public async Task IgnoreStaleUnregister()
    {
        var (_, ops) = await Create();
        var a1 = Address("g", Silo(1));
        var b1 = a1.WithSilo(Silo(2));
        await ops.Register(a1, Token);
        await ops.Unregister(a1, Token);
        Assert.Null(await ops.Lookup(a1.GrainId, Token));
        await ops.Register(b1, Token);
        await ops.Unregister(a1, Token);
        Assert.Equal(b1, await ops.Lookup(a1.GrainId, Token));
    }

    [Fact]
    public async Task AllowRepeatedUnregister()
    {
        var (_, ops) = await Create();
        var a1 = Address("g", Silo(1));
        await ops.Unregister(a1, Token);
        await ops.Register(a1, Token);
        await ops.Unregister(a1, Token);
        await ops.Unregister(a1, Token);
    }

    [Fact]
    public async Task ReplaceKnownRegistration()
    {
        var (_, ops) = await Create();
        var a1 = Address("g", Silo(1));
        var b1 = a1.WithSilo(Silo(2));
        await ops.Register(a1, Token);
        Assert.Equal(b1, await ops.Register(b1, a1, Token));
        Assert.Equal(b1, await ops.Lookup(a1.GrainId, Token));
    }

    [Fact]
    public async Task NeverExpireEntries()
    {
        var (store, ops) = await Create();
        var a1 = Address("g", Silo(1));
        await ops.Register(a1, Token);
        var config = (await store.Store.JetStreamContext.GetStreamAsync($"KV_{store.Store.Bucket}")).Info.Config;
        Assert.Equal(TimeSpan.Zero, config.MaxAge);
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.Equal(a1, await ops.Lookup(a1.GrainId, Token));
    }

    [Theory]
    [InlineData("with.dots/and slashes and żółć")]
    [InlineData("*")]
    [InlineData(">")]
    public async Task AcceptUnusualIdentifiers(string key)
    {
        var (_, ops) = await Create();
        var a1 = Address(key, Silo(1), "ty.pe");
        await ops.Register(a1, Token);
        Assert.Equal(a1, await ops.Lookup(a1.GrainId, Token));
    }

    [Fact]
    public async Task LookupNothingWhenRegistrationInterruptedAfterIndex()
    {
        var (store, ops) = await Create();
        var a1 = Address("g", Silo(1));
        var grain = DirectoryKeys.EncodeGrain(a1.GrainId);
        await store.PutAddress(DirectoryKeys.Index(DirectoryKeys.EncodeSilo(a1.SiloAddress!), grain), a1, Token);
        Assert.Null(await ops.Lookup(a1.GrainId, Token));
    }

    [Fact]
    public async Task RegisterSiloOnFirstRegistration()
    {
        var (store, ops) = await Create();
        var silo = Silo(1);
        await ops.Register(Address("g", silo), Token);
        var registry = await store.Keys(DirectoryKeys.AllRegistry, Token);
        Assert.Equal([DirectoryKeys.Registry(DirectoryKeys.EncodeSilo(silo))], registry);
    }

    [Fact]
    public async Task TombstoneReportedSilosIdempotently()
    {
        var (store, ops) = await Create();
        var silos = new List<SiloAddress> { Silo(1), Silo(2) };
        await ops.UnregisterSilos(silos, Token);
        await ops.UnregisterSilos(silos, Token);
        Assert.Equal(2, (await store.Keys(DirectoryKeys.AllTombstones, Token)).Count);
    }
}

internal static class AddressExtensions
{
    public static GrainAddress WithSilo(this GrainAddress address, SiloAddress silo) => new() {
        GrainId = address.GrainId, ActivationId = ActivationId.NewId(), SiloAddress = silo
    };
}
