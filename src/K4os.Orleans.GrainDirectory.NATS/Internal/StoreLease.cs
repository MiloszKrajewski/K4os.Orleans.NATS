using K4os.Orleans.NATS;
using NATS.Client.Core;
using NATS.Client.KeyValueStore;

namespace K4os.Orleans.GrainDirectory.NATS.Internal;

/// <summary>
/// Non-blocking, TTL based lease. Acquired with <c>TryCreate</c>, renewed with revision check
/// (which also fences a superseded holder). Either <see cref="Complete"/>d (key stays for cooldown)
/// or <see cref="Release"/>d (key removed). On failure key is kept, so TTL acts as backoff.
/// </summary>
internal sealed class StoreLease
{
    private static readonly NatsUtf8PrimitivesSerializer<DateTime> Serializer =
        NatsUtf8PrimitivesSerializer<DateTime>.Default;

    private readonly INatsKVStore _store;
    private readonly string _key;
    private readonly TimeSpan _ttl;
    private ulong _revision;

    private StoreLease(INatsKVStore store, string key, TimeSpan ttl, ulong revision)
    {
        _store = store;
        _key = key;
        _ttl = ttl;
        _revision = revision;
    }

    private static DateTime Now => DateTime.UtcNow;

    /// <summary>Tries to take the lease. Returns <c>null</c> if somebody else holds it (never waits).</summary>
    public static async Task<StoreLease?> TryAcquire(
        INatsKVStore store, string key, TimeSpan ttl, CancellationToken token)
    {
        var result = await store.TryCreateAsync(key, Now, ttl, Serializer, token);
        return
            result.Success ? new StoreLease(store, key, ttl, result.Value) :
            result.Error is NatsKVCreateException or NatsKVWrongLastRevisionException ? null :
            throw result.Error;
    }

    /// <summary>Extends the lease. Returns <c>false</c> when it is lost (expired and taken by somebody else).</summary>
    public async Task<bool> Renew(CancellationToken token)
    {
        var result = await _store.TryUpdateAsync(_key, Now, _revision, _ttl, Serializer, token);
        if (result.Success) _revision = result.Value;
        return result.Success;
    }

    /// <summary>Marks work as done and keeps the key for <paramref name="cooldown"/>. Failure is ignored.</summary>
    public async Task Complete(TimeSpan cooldown, CancellationToken token)
    {
        var result = await _store.TryUpdateAsync(_key, Now, _revision, cooldown, Serializer, token);
        if (result.Success) _revision = result.Value;
    }

    /// <summary>Removes the lease (only if still ours). Failure is ignored.</summary>
    public async Task Release(CancellationToken token)
    {
        var options = new NatsKVDeleteOpts { Revision = _revision };
        _ = await _store.TryDeleteAsync(_key, options, token);
    }

    /// <summary>
    /// Runs <paramref name="work"/> while renewing the lease at 1/3 of TTL. Token passed to work is
    /// cancelled when the lease is lost. Returns <c>true</c> if work finished while lease was still held.
    /// </summary>
    public async Task<bool> Hold(Func<CancellationToken, Task> work, CancellationToken token)
    {
        using var lost = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var stop = new CancellationTokenSource();
        var renewing = RenewLoop(lost, stop.Token);
        try { await work(lost.Token); }
        catch (OperationCanceledException) when (lost.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return false; // lease lost: work was interrupted on purpose
        }
        finally
        {
            await stop.CancelAsync();
            await renewing;
        }
        return !lost.IsCancellationRequested;
    }

    private async Task RenewLoop(CancellationTokenSource lost, CancellationToken stop)
    {
        var interval = (_ttl / 3).NotLessThan(TimeSpan.FromMilliseconds(200));
        try
        {
            while (true)
            {
                await Task.Delay(interval, stop);
                if (!await TryRenew(lost.Token)) { await lost.CancelAsync(); return; }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task<bool> TryRenew(CancellationToken token)
    {
        try { return await Renew(token); }
        catch (OperationCanceledException) { throw; }
        catch { return true; } // transient error: do not give up before TTL really passes
    }
}
