using K4os.Orleans.GrainDirectory.NATS.Internal;
using Xunit;

namespace K4os.Orleans.NATS.Tests.Directory;

public class StoreLeaseShould: DirectoryTestBase
{
    public StoreLeaseShould(NatsConnectionFixture fixture): base(fixture) { }

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task NotBlockWhenHeldBySomebodyElse()
    {
        var store = (await OpenStore()).Store;
        var first = await StoreLease.TryAcquire(store, "l.x", Ttl, Token);
        var second = await StoreLease.TryAcquire(store, "l.x", Ttl, Token);
        Assert.NotNull(first);
        Assert.Null(second);
    }

    [Fact]
    public async Task BeAvailableAgainAfterRelease()
    {
        var store = (await OpenStore()).Store;
        var first = await StoreLease.TryAcquire(store, "l.x", Ttl, Token);
        await first!.Release(Token);
        Assert.NotNull(await StoreLease.TryAcquire(store, "l.x", Ttl, Token));
    }

    [Fact]
    public async Task ExpireWhenHolderCrashes()
    {
        var store = (await OpenStore()).Store;
        Assert.NotNull(await StoreLease.TryAcquire(store, "l.x", TimeSpan.FromSeconds(1), Token));
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.NotNull(await StoreLease.TryAcquire(store, "l.x", Ttl, Token));
    }

    [Fact]
    public async Task FenceSupersededHolder()
    {
        var store = (await OpenStore()).Store;
        var old = await StoreLease.TryAcquire(store, "l.x", TimeSpan.FromSeconds(1), Token);
        await Task.Delay(TimeSpan.FromSeconds(3));
        var current = await StoreLease.TryAcquire(store, "l.x", Ttl, Token);
        Assert.NotNull(current);
        Assert.False(await old!.Renew(Token));
        await old.Complete(TimeSpan.FromSeconds(1), Token);
        Assert.True(await current!.Renew(Token));
    }

    [Fact]
    public async Task ExpireAfterCooldown()
    {
        var store = (await OpenStore()).Store;
        var lease = await StoreLease.TryAcquire(store, "l.x", Ttl, Token);
        await lease!.Complete(TimeSpan.FromSeconds(3), Token);
        await Task.Delay(TimeSpan.FromSeconds(4)); // cooldown (3s) is over
        Assert.NotNull(await StoreLease.TryAcquire(store, "l.x", Ttl, Token));
    }

    [Fact]
    public async Task NotRestartDuringCooldown()
    {
        var store = (await OpenStore()).Store;
        var lease = await StoreLease.TryAcquire(store, "l.x", TimeSpan.FromSeconds(1), Token);
        await lease!.Complete(TimeSpan.FromSeconds(30), Token);
        await Task.Delay(TimeSpan.FromSeconds(2)); // run TTL passed, cooldown not
        Assert.Null(await StoreLease.TryAcquire(store, "l.x", Ttl, Token));
    }

    [Fact]
    public async Task KeepHoldingWhileWorkRuns()
    {
        var store = (await OpenStore()).Store;
        var lease = await StoreLease.TryAcquire(store, "l.x", TimeSpan.FromSeconds(2), Token);
        var finished = await lease!.Hold(_ => Task.Delay(TimeSpan.FromSeconds(5)), Token);
        Assert.True(finished);
        Assert.Null(await StoreLease.TryAcquire(store, "l.x", Ttl, Token));
    }

    [Fact]
    public async Task CancelWorkWhenLeaseIsLost()
    {
        var store = (await OpenStore()).Store;
        var lease = await StoreLease.TryAcquire(store, "l.x", TimeSpan.FromSeconds(2), Token);
        var finished = await lease!.Hold(async t => {
            await store.DeleteAsync("l.x", cancellationToken: t); // somebody takes it away
            await Task.Delay(TimeSpan.FromSeconds(10), t);
        }, Token);
        Assert.False(finished);
    }
}
