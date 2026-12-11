using Orleans;
using K4os.Orleans.Persistence.NATS.Configuration;
using K4os.Orleans.Persistence.NATS.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NATS.Net;
using Orleans.Configuration;
using Orleans.Runtime;
using Orleans.Storage;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class GrainStorageShould: IClassFixture<NatsConnectionFixture>
{
    public class Counter
    {
        public string Text { get; set; } = "";
        public int Value { get; set; }
    }

    private class TestSerializer: IGrainStorageSerializer
    {
        public BinaryData Serialize<T>(T? input) =>
            new(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(input));

        public T Deserialize<T>(BinaryData input) =>
            System.Text.Json.JsonSerializer.Deserialize<T>(input.ToMemory().Span)!;
    }

    private class Lifecycle: ISiloLifecycle
    {
        private readonly List<(int Stage, ILifecycleObserver Observer)> _observers = new();

        public int HighestCompletedStage => 0;
        public int LowestStoppedStage => 0;

        public IDisposable Subscribe(string observerName, int stage, ILifecycleObserver observer)
        {
            _observers.Add((stage, observer));
            return new EmptyDisposable();
        }

        public async Task Start()
        {
            foreach (var (_, o) in _observers.OrderBy(x => x.Stage)) await o.OnStart(CancellationToken.None);
        }

        private class EmptyDisposable: IDisposable { public void Dispose() { } }
    }

    private readonly NatsConnectionFixture _fixture;

    public GrainStorageShould(NatsConnectionFixture fixture) => _fixture = fixture;

    private async Task<NatsGrainStorage> CreateStorage()
    {
        var kvContext = _fixture.Connection.CreateJetStreamContext().CreateKeyValueStoreContext();
        var options = Options.Create(new ClusterOptions { ServiceId = Guid.NewGuid().ToString("N"), ClusterId = "c" });
        var storage = new NatsGrainStorage(
            "test", new TestSerializer(), NullLogger<NatsGrainStorage>.Instance,
            options, new NatsStorageOptions(), kvContext);
        var lifecycle = new Lifecycle();
        storage.Participate(lifecycle);
        await lifecycle.Start();
        return storage;
    }

    private static GrainId Id(string key = "grain-1") => GrainId.Create("test-grain", key);

    private static GrainState<Counter> State(string text = "", int value = 0) =>
        new() { State = new Counter { Text = text, Value = value } };

    private static async Task<GrainState<Counter>> Read(NatsGrainStorage storage, GrainId id)
    {
        var state = new GrainState<Counter>();
        await storage.ReadStateAsync("counter", id, state);
        return state;
    }

    [Fact]
    public async Task ReadBackWhatWasWritten()
    {
        var storage = await CreateStorage();
        var written = State("hello", 42);
        await storage.WriteStateAsync("counter", Id(), written);

        var read = await Read(storage, Id());
        Assert.True(read.RecordExists);
        Assert.Equal("hello", read.State!.Text);
        Assert.Equal(42, read.State!.Value);
        Assert.Equal(written.ETag, read.ETag);
    }

    [Fact]
    public async Task ReadUnknownGrainAsEmpty()
    {
        var storage = await CreateStorage();
        var read = await Read(storage, Id("never-written"));
        Assert.False(read.RecordExists);
        Assert.Null(read.ETag);
        Assert.Equal(0, read.State!.Value);
    }

    [Fact]
    public async Task RejectWriteWithStaleETag()
    {
        var storage = await CreateStorage();
        var first = State("a", 1);
        await storage.WriteStateAsync("counter", Id(), first);
        var stale = first.ETag;
        await storage.WriteStateAsync("counter", Id(), first);

        var conflicting = State("b", 2);
        conflicting.ETag = stale;
        await Assert.ThrowsAsync<InconsistentStateException>(
            () => storage.WriteStateAsync("counter", Id(), conflicting));

        var read = await Read(storage, Id());
        Assert.Equal("a", read.State!.Text);
    }

    [Fact]
    public async Task RejectCreateWhenRecordAlreadyExists()
    {
        var storage = await CreateStorage();
        await storage.WriteStateAsync("counter", Id(), State("a"));
        await Assert.ThrowsAsync<InconsistentStateException>(
            () => storage.WriteStateAsync("counter", Id(), State("b")));
    }

    [Fact]
    public async Task AllowSuccessiveWritesWithReturnedETag()
    {
        var storage = await CreateStorage();
        var state = State("a", 1);
        await storage.WriteStateAsync("counter", Id(), state);
        var etag1 = ulong.Parse(state.ETag!);

        state.State!.Value = 2;
        await storage.WriteStateAsync("counter", Id(), state);
        var etag2 = ulong.Parse(state.ETag!);

        Assert.True(etag2 > etag1);
        Assert.Equal(2, (await Read(storage, Id())).State!.Value);
    }

    [Fact]
    public async Task RejectClearWithStaleETag()
    {
        var storage = await CreateStorage();
        var state = State("a", 1);
        await storage.WriteStateAsync("counter", Id(), state);
        var stale = state.ETag;
        await storage.WriteStateAsync("counter", Id(), state);

        var clearing = State();
        clearing.ETag = stale;
        await Assert.ThrowsAsync<InconsistentStateException>(
            () => storage.ClearStateAsync("counter", Id(), clearing));
        Assert.True((await Read(storage, Id())).RecordExists);
    }

    [Fact]
    public async Task ReadAsMissingAfterClear()
    {
        var storage = await CreateStorage();
        var state = State("a", 1);
        await storage.WriteStateAsync("counter", Id(), state);
        await storage.ClearStateAsync("counter", Id(), state);

        var read = await Read(storage, Id());
        Assert.False(read.RecordExists);
        Assert.Null(read.ETag);
    }

    [Theory]
    [InlineData("with spaces")]
    [InlineData("with/slash/es")]
    [InlineData("zażółć gęślą jaźń 🙂")]
    [InlineData("a.b*c>d")]
    public async Task HandleUnusualGrainKeys(string key)
    {
        var storage = await CreateStorage();
        await storage.WriteStateAsync("counter", Id(key), State(key, 7));

        var read = await Read(storage, Id(key));
        Assert.True(read.RecordExists);
        Assert.Equal(key, read.State!.Text);
    }
}
