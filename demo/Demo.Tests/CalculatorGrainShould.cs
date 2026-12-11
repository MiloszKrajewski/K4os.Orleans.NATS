using Microsoft.Extensions.Configuration;
using Calc.Contracts;
using Orleans.Hosting;
using Orleans.Streams;
using Orleans.TestingHost;
using Xunit;

namespace Demo.Tests;

public class ClusterFixture: IDisposable
{
    public TestCluster Cluster { get; }

    public ClusterFixture()
    {
        var builder = new TestClusterBuilder(1);
        builder.AddSiloBuilderConfigurator<Silo>();
        builder.AddClientBuilderConfigurator<Client>();
        Cluster = builder.Build();
        Cluster.Deploy();
    }

    public void Dispose() => Cluster.StopAllSilos();

    private class Silo: ISiloConfigurator
    {
        public void Configure(ISiloBuilder silo) => silo
            .AddMemoryGrainStorage(CalcConstants.GrainStorage)
            .AddMemoryGrainStorage("PubSubStore")
            .AddMemoryStreams(CalcConstants.StreamProvider);
    }

    private class Client: IClientBuilderConfigurator
    {
        public void Configure(IConfiguration configuration, IClientBuilder client) =>
            client.AddMemoryStreams(CalcConstants.StreamProvider);
    }
}

public class CalculatorGrainShould: IClassFixture<ClusterFixture>
{
    private readonly ClusterFixture _fixture;

    public CalculatorGrainShould(ClusterFixture fixture) => _fixture = fixture;

    private static string NewKey() => Guid.NewGuid().ToString("N");

    private ICalculatorGrain Calc(string key) =>
        _fixture.Cluster.GrainFactory.GetGrain<ICalculatorGrain>(key);

    private static async Task Rejected(Task task) =>
        await Assert.ThrowsAsync<CalcRejectedException>(() => task);

    private async Task<ICalculatorGrain> With(params decimal[] values)
    {
        var calc = Calc(NewKey());
        foreach (var v in values) await calc.Push(v);
        return calc;
    }

    [Fact]
    public async Task PushAndPeek()
    {
        var calc = Calc(NewKey());
        await calc.Push(5);
        var peek = await calc.Peek();
        Assert.Equal(5, peek.Value);
        Assert.Equal([5m], peek.Stack);
    }

    [Fact]
    public async Task Pop()
    {
        var calc = await With(1, 2);
        var pop = await calc.Pop();
        Assert.Equal(2, pop.Value);
        Assert.Equal([1m], pop.Stack);
    }

    [Fact]
    public async Task KeepKeysIndependent()
    {
        var a = await With(5);
        await Rejected(Calc(NewKey()).Peek());
        Assert.Equal(5, (await a.Peek()).Value);
    }

    [Fact]
    public async Task RejectPopAndPeekOnEmptyStack()
    {
        var calc = Calc(NewKey());
        await Rejected(calc.Pop());
        await Rejected(calc.Peek());
        await calc.Push(1);
        Assert.Equal([1m], (await calc.Peek()).Stack);
    }

    [Fact]
    public async Task SubtractInOperandOrder() =>
        Assert.Equal([7m], (await (await With(10, 3)).Sub()).Stack);

    [Fact]
    public async Task DivideInOperandOrder() =>
        Assert.Equal([3m], (await (await With(12, 4)).Div()).Stack);

    [Fact]
    public async Task AddAndMultiply()
    {
        var calc = await With(2, 5);
        await calc.Add();
        await calc.Push(3);
        Assert.Equal([21m], (await calc.Mul()).Stack);
    }

    [Fact]
    public async Task RejectArithmeticWithFewerThanTwoValues()
    {
        var calc = await With(4);
        await Rejected(calc.Add());
        await Rejected(calc.Sub());
        await Rejected(calc.Mul());
        await Rejected(calc.Div());
        Assert.Equal([4m], (await calc.Peek()).Stack);
    }

    [Fact]
    public async Task RejectDivisionByZeroWithoutChangingState()
    {
        var calc = await With(8, 0);
        await Rejected(calc.Div());
        Assert.Equal([8m, 0m], (await calc.Peek()).Stack);
    }

    [Fact]
    public async Task Copy()
    {
        var a = Calc(NewKey());
        await a.Push(9);
        var bKey = NewKey();
        var copied = await Calc(bKey).Copy(a.GetPrimaryKeyString());
        Assert.Equal([9m], copied.Stack);
        Assert.Equal([9m], (await a.Peek()).Stack);
    }

    [Fact]
    public async Task RejectCopyFromEmpty()
    {
        var b = await With(1);
        await Rejected(b.Copy(NewKey()));
        Assert.Equal([1m], (await b.Peek()).Stack);
    }

    [Fact]
    public async Task CopyFromItself()
    {
        var a = await With(4);
        Assert.Equal([4m, 4m], (await a.Copy(a.GetPrimaryKeyString())).Stack);
    }

    [Fact]
    public async Task CompleteMutualCopy()
    {
        var a = await With(1);
        var b = await With(2);
        var ab = a.Copy(b.GetPrimaryKeyString());
        var ba = b.Copy(a.GetPrimaryKeyString());

        var all = Task.WhenAll(ab, ba);
        Assert.Same(all, await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(10))));
        await all;
    }

    [Fact]
    public async Task ShowServingSilo()
    {
        var response = await Calc(NewKey()).Push(1);
        Assert.False(string.IsNullOrEmpty(response.Silo));
    }

    private async Task<(Func<Task<CalcEvent?>> Next, Func<Task> Close)> Observe(string key)
    {
        var events = new System.Collections.Concurrent.ConcurrentQueue<CalcEvent>();
        var stream = _fixture.Cluster.Client
            .GetStreamProvider(CalcConstants.StreamProvider)
            .GetStream<CalcEvent>(StreamId.Create(CalcConstants.StreamNamespace, key));
        var handle = await stream.SubscribeAsync((e, _) => { events.Enqueue(e); return Task.CompletedTask; });

        async Task<CalcEvent?> Next()
        {
            for (var i = 0; i < 40; i++)
            {
                if (events.TryDequeue(out var e)) return e;
                await Task.Delay(100);
            }
            return null;
        }

        return (Next, () => handle.UnsubscribeAsync());
    }

    [Fact]
    public async Task PublishEventAfterPush()
    {
        var key = NewKey();
        var (next, close) = await Observe(key);
        await Calc(key).Push(5);

        var e = await next();

        Assert.NotNull(e);
        Assert.Equal(("push", 5m, key), (e.Operation, e.Value, e.Key));
        await close();
    }

    [Fact]
    public async Task NotPublishEventForRejectedOperation()
    {
        var key = NewKey();
        var (next, close) = await Observe(key);
        await Rejected(Calc(key).Pop());

        Assert.Null(await next());
        await close();
    }
}
