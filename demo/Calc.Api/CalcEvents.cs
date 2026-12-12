using System.Text.Json;
using System.Threading.Channels;
using Calc.Contracts;
using Orleans.Streams;

namespace Calc.Api;

public static class CalcEvents
{
    /// <summary>
    /// Writes the events of one calculator as server-sent events for as long as the caller listens.
    /// Headers (and a comment line) are flushed once the subscription is live, so clients see the
    /// connection as established before the first event arrives.
    /// </summary>
    public static async Task Stream(IClusterClient client, string key, HttpResponse response, CancellationToken token)
    {
        var channel = Channel.CreateUnbounded<CalcEvent>();
        var stream = client
            .GetStreamProvider(CalcConstants.StreamProvider)
            .GetStream<CalcEvent>(StreamId.Create(CalcConstants.StreamNamespace, key));
        var handle = await stream.SubscribeAsync(new ChannelObserver(channel.Writer));
        try
        {
            await Open(response, token);
            await foreach (var e in channel.Reader.ReadAllAsync(token)) await Write(response, e, token);
        }
        catch (OperationCanceledException) { /* caller disconnected */ }
        finally
        {
            await handle.UnsubscribeAsync();
        }
    }

    private static async Task Open(HttpResponse response, CancellationToken token)
    {
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        await response.WriteAsync(": connected\n\n", token);
        await response.Body.FlushAsync(token);
    }

    private static async Task Write(HttpResponse response, CalcEvent e, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(e, JsonSerializerOptions.Web);
        await response.WriteAsync($"event: calc\ndata: {json}\n\n", token);
        await response.Body.FlushAsync(token);
    }

    private sealed class ChannelObserver(ChannelWriter<CalcEvent> writer): IAsyncObserver<CalcEvent>
    {
        public async Task OnNextAsync(CalcEvent item, StreamSequenceToken? token = null) =>
            await writer.WriteAsync(item);

        public Task OnCompletedAsync() { writer.TryComplete(); return Task.CompletedTask; }
        public Task OnErrorAsync(Exception ex) { writer.TryComplete(ex); return Task.CompletedTask; }
    }
}
