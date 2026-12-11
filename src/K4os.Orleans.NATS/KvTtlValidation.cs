using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.KeyValueStore;

namespace K4os.Orleans.NATS;

/// <summary>
/// Validates that a KV bucket can be safely used with per-key TTL (<c>Nats-TTL</c> header).
/// </summary>
internal static class KvTtlValidation
{
    /// <summary>
    /// Verifies that bucket has message TTL enabled and keeps just one revision per key.
    /// Without <c>History == 1</c> expiry of the newest revision would reveal the previous one.
    /// </summary>
    /// <param name="store">KV store to check.</param>
    /// <param name="token">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Bucket does not meet the requirements.</exception>
    public static async Task EnsureTtlSupportAsync(INatsKVStore store, CancellationToken token = default)
    {
        var stream = await store.JetStreamContext.GetStreamAsync($"KV_{store.Bucket}", cancellationToken: token);
        Validate(store.Bucket, stream.Info.Config);
    }

    internal static void Validate(string bucket, StreamConfig config)
    {
        if (!config.AllowMsgTTL)
            throw new InvalidOperationException(
                $"KV bucket '{bucket}' does not support per-key TTL (message TTL is disabled). " +
                "It requires NATS Server 2.11+ and a bucket with message TTL enabled.");

        if (config.MaxMsgsPerSubject != 1)
            throw new InvalidOperationException(
                $"KV bucket '{bucket}' has History = {config.MaxMsgsPerSubject}, " +
                "but per-key TTL requires History == 1, otherwise expired key may reveal its previous value.");
    }
}
