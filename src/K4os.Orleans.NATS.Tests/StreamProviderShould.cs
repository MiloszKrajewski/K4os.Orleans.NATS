using K4os.Orleans.Streaming.NATS.Configuration;
using K4os.Orleans.Streaming.NATS.Silo.Hosting;
using K4os.Orleans.Streaming.NATS.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Net;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Providers.Streams.Common;
using Orleans.Runtime;
using Orleans.Serialization;
using Orleans.Streams;
using Xunit;

namespace K4os.Orleans.NATS.Tests;

public class StreamProviderShould: IClassFixture<NatsConnectionFixture>
{
    private const string Group = "orleans";
    private static readonly TimeSpan AckWait = TimeSpan.FromSeconds(2);

    private readonly NatsConnectionFixture _fixture;

    public StreamProviderShould(NatsConnectionFixture fixture) => _fixture = fixture;

    private INatsJSContext JsContext => _fixture.Connection.CreateJetStreamContext();

    private static Serializer CreateSerializer() =>
        new ServiceCollection()
            .AddSerializer(b => b.AddAssembly(typeof(NatsAdapterFactory).Assembly))
            .BuildServiceProvider()
            .GetRequiredService<Serializer>();

    private static NatsAdapterFactory CreateFactory(NatsStreamingOptions options, string name = "test") =>
        new(
            name, options,
            new HashRingStreamQueueMapperOptions { TotalQueueCount = 1 },
            new SimpleQueueCacheOptions(),
            Options.Create(new ClusterOptions { ServiceId = Guid.NewGuid().ToString("N"), ClusterId = "c" }),
            CreateSerializer(), NullLoggerFactory.Instance);

    private sealed record Setup(IQueueAdapter Adapter, IQueueAdapterReceiver Receiver, QueueId Queue, string StreamName);

    private async Task<Setup> CreateSetup()
    {
        var streamName = $"test-{Guid.NewGuid():N}";
        var factory = CreateFactory(new NatsStreamingOptions {
            Connector = () => JsContext,
            StreamNameGenerator = (_, _) => streamName
        });
        var adapter = await factory.CreateAdapter();
        var queue = factory.GetStreamQueueMapper().GetAllQueues().Single();
        var receiver = adapter.CreateReceiver(queue);
        // consumer must exist before publishing: stream uses interest retention
        await receiver.Initialize(TimeSpan.FromSeconds(10));
        await ShortenAckWait(streamName);
        return new Setup(adapter, receiver, queue, streamName);
    }

    private async Task ShortenAckWait(string streamName) =>
        await JsContext.CreateOrUpdateConsumerAsync(
            streamName,
            new ConsumerConfig(Group) { AckPolicy = ConsumerConfigAckPolicy.Explicit, AckWait = AckWait });

    private static StreamId NewStreamId() => StreamId.Create("test-ns", Guid.NewGuid().ToString("N"));

    private static Task Publish(IQueueAdapter adapter, StreamId id, params string[] events) =>
        adapter.QueueMessageBatchAsync(id, events, null, new Dictionary<string, object>());

    private static async Task<IList<IBatchContainer>> PollUntil(
        IQueueAdapterReceiver receiver, int expected, TimeSpan timeout)
    {
        var result = new List<IBatchContainer>();
        var deadline = DateTime.UtcNow + timeout;
        while (result.Count < expected && DateTime.UtcNow < deadline)
            result.AddRange(await receiver.GetQueueMessagesAsync(10, CancellationToken.None));
        return result;
    }

    private static string[] Events(IBatchContainer batch) =>
        batch.GetEvents<string>().Select(x => x.Item1).ToArray();

    [Fact]
    public async Task ReceiveEventsInOrderForStream()
    {
        var s = await CreateSetup();
        var id = NewStreamId();
        await Publish(s.Adapter, id, "a", "b");
        await Publish(s.Adapter, id, "c");
        await Publish(s.Adapter, id, "d", "e", "f");

        var batches = await PollUntil(s.Receiver, 3, TimeSpan.FromSeconds(10));

        Assert.Equal(3, batches.Count);
        Assert.All(batches, b => Assert.Equal(id, b.StreamId));
        Assert.Equal(["a", "b"], Events(batches[0]));
        Assert.Equal(["c"], Events(batches[1]));
        Assert.Equal(["d", "e", "f"], Events(batches[2]));
    }

    [Fact]
    public async Task ReturnNothingWhenQueueIsEmpty()
    {
        var s = await CreateSetup();
        var batches = await s.Receiver.GetQueueMessagesAsync(10, CancellationToken.None);
        Assert.Empty(batches);
    }

    [Fact]
    public async Task NotRedeliverAcknowledgedMessages()
    {
        var s = await CreateSetup();
        await Publish(s.Adapter, NewStreamId(), "a");
        var batches = await PollUntil(s.Receiver, 1, TimeSpan.FromSeconds(10));
        Assert.Single(batches);

        await s.Receiver.MessagesDeliveredAsync(batches, CancellationToken.None);
        await Task.Delay(AckWait + TimeSpan.FromSeconds(1));

        Assert.Empty(await s.Receiver.GetQueueMessagesAsync(10, CancellationToken.None));
    }

    [Fact]
    public async Task RedeliverUnacknowledgedMessages()
    {
        var s = await CreateSetup();
        var id = NewStreamId();
        await Publish(s.Adapter, id, "a");
        var first = await PollUntil(s.Receiver, 1, TimeSpan.FromSeconds(10));
        Assert.Single(first);

        var again = await PollUntil(s.Receiver, 1, AckWait + TimeSpan.FromSeconds(10));

        Assert.Single(again);
        Assert.Equal(id, again[0].StreamId);
        Assert.Equal(["a"], Events(again[0]));
    }

    [Fact]
    public async Task PreferConnectorOverNatsUrl()
    {
        var streamName = $"test-{Guid.NewGuid():N}";
        var factory = CreateFactory(new NatsStreamingOptions {
            NatsUrl = new Uri("nats://127.0.0.1:1"), // nothing listens there
            Connector = () => JsContext,
            StreamNameGenerator = (_, _) => streamName
        });
        var adapter = await factory.CreateAdapter();
        var receiver = adapter.CreateReceiver(factory.GetStreamQueueMapper().GetAllQueues().Single());
        await receiver.Initialize(TimeSpan.FromSeconds(10));

        await Publish(adapter, NewStreamId(), "x");
        var batches = await PollUntil(receiver, 1, TimeSpan.FromSeconds(10));

        Assert.Single(batches);
    }

    [Fact]
    public void PassConnectorThroughSiloConfigurator()
    {
        var context = JsContext;
        var services = new ServiceCollection();
        var configurator = new SiloNatsStreamConfigurator("test", configure => configure(services));
        configurator.ConfigureNats(ob => ob.Configure(o => {
            o.NatsUrl = new Uri("nats://127.0.0.1:1");
            o.Connector = () => context;
        }));

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<NatsStreamingOptions>>().Get("test");

        Assert.Same(context, options.Connector!.Invoke());
        Assert.NotNull(options.NatsUrl);
    }
}
