using Microsoft.Extensions.Primitives;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.KeyValueStore;

namespace K4os.Orleans.NATS;

/// <summary>
/// NATS client (3.x) allows setting per-key TTL only when creating an entry, 
/// not when updating it. Server supports it though (<c>Nats-TTL</c> header on any publish),
/// so renewal is done by publishing directly to KV subject, exactly like the client does.
/// </summary>
internal static class StoreExtensions
{
    private const string ExpectedLastSubjectSequenceHeader = "Nats-Expected-Last-Subject-Sequence";
    private const string TtlHeader = "Nats-TTL";

    public static async ValueTask<NatsResult<ulong>> TryUpdateAsync<T>(
        this INatsKVStore store, string key, T value, ulong revision, TimeSpan ttl,
        INatsSerialize<T>? serializer, CancellationToken token)
    {
        var headers = new NatsHeaders { { ExpectedLastSubjectSequenceHeader, revision.ToString() } };
        // REVIEW: was `(int) ttl.TotalSeconds` (truncates, sub-second TTL became "0s"); now shared ToTtlString
        if (ttl > TimeSpan.Zero) headers.Add(TtlHeader, ToTtlString(ttl));

        var subject = $"$KV.{store.Bucket}.{key}";
        var published = await store.JetStreamContext.TryPublishAsync(
            subject, value, serializer, headers: headers, cancellationToken: token);
        return published.Success ? ToRevision(published.Value) : published.Error;
    }

    // REVIEW: moved here from NatsMembershipTable.PutWithTtl. Unconditional write (last writer wins) with per-key TTL:
    // KV API offers TTL only on create/update, so this publishes straight to the KV subject with the Nats-TTL
    // header and no revision check. Uses store.Bucket instead of the table's own _bucketName.
    public static async ValueTask PutAsync<T>(
        this INatsKVStore store, string key, T value, TimeSpan ttl,
        INatsSerialize<T>? serializer, CancellationToken token)
    {
        var headers = new NatsHeaders { { TtlHeader, ToTtlString(ttl) } };
        await store.JetStreamContext.PublishAsync(
            $"$KV.{store.Bucket}.{key}", value, serializer, headers: headers, cancellationToken: token);
    }

    // NATS minimum per-message TTL is 1 second
    private static string ToTtlString(TimeSpan ttl) =>
        $"{Math.Max(1L, (long) Math.Ceiling(ttl.TotalSeconds))}s";

    private static NatsResult<ulong> ToRevision(PubAckResponse ack) =>
        ack.Error is { } error ? ToException(error) :
        ack.Duplicate ? new NatsJSDuplicateMessageException(ack.Seq) : 
        ack.Seq;

    private static Exception ToException(ApiError error) =>
        error is { Code: 400, ErrCode: 10071 or 10164 }
        && error.Description?.StartsWith("wrong last sequence", StringComparison.OrdinalIgnoreCase) == true
            ? new NatsKVWrongLastRevisionException(error)
            : new NatsJSApiException(error);
}
