using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Calc.Contracts;
using Orleans.Streams;

namespace Calc.Api;

public static class CalcEvents
{
    /// <summary>Subscribes to the event stream of one calculator for as long as the caller listens.</summary>
    public static async IAsyncEnumerable<CalcEvent> Observe(
        IClusterClient client, string key, [EnumeratorCancellation] CancellationToken token)
    {
        var channel = Channel.CreateUnbounded<CalcEvent>();
        var stream = client
            .GetStreamProvider(CalcConstants.StreamProvider)
            .GetStream<CalcEvent>(StreamId.Create(CalcConstants.StreamNamespace, key));
        var handle = await stream.SubscribeAsync(new ChannelObserver(channel.Writer));
        try
        {
            await foreach (var e in channel.Reader.ReadAllAsync(token)) yield return e;
        }
        finally
        {
            await handle.UnsubscribeAsync();
        }
    }

    private sealed class ChannelObserver(ChannelWriter<CalcEvent> writer): IAsyncObserver<CalcEvent>
    {
        public async Task OnNextAsync(CalcEvent item, StreamSequenceToken? token = null) =>
            await writer.WriteAsync(item);

        public Task OnCompletedAsync() { writer.TryComplete(); return Task.CompletedTask; }
        public Task OnErrorAsync(Exception ex) { writer.TryComplete(ex); return Task.CompletedTask; }
    }
}
