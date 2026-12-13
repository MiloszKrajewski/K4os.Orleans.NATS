# Distributed lock on NATS KV

Status: idea only. This note is here to save time the next time a distributed lock is needed. It is not a spec.
The implementation here (`StoreLock`) was removed because no provider used it (it is in git history). A working,
simpler version lives in the sibling project `K4os.NatsTransit` (`K4os.NatsTransit.Locking`:
`NatsDistributedLocks`, `AcquiredLock`, `LockStoreObserver`). Names below are sketches.

## Idea

A lock is **one key in a KV bucket**. Whoever manages to *create* the key owns the lock.

1. **Key with a short expiry.** If the owner dies, the key disappears on its own and the lock is free again.
   Two ways to get the expiry:
   - bucket-level `MaxAge` (what NatsTransit does): simplest, works on any NATS server, but one TTL for every
     lock in the bucket;
   - per-key `Nats-TTL` header (NATS Server 2.11+, bucket needs `AllowMsgTTL`): different TTL per lock, but
     the .NET client does not expose it on update, so renewal has to publish to `$KV.{bucket}.{key}` itself.
2. **Renewal loop.** While the owner is alive it re-writes the key every ~1/3 of the TTL. The TTL stays short
   (seconds), the lock can be held for as long as needed.
3. **`using` scope.** The lock is a handle. Disposing it stops the renewal and releases the key.
4. **Waiting.** Whoever does not get the lock waits and tries again. Two ways to wait, usable together:
   - **Looping timeout** (the part that must be there): wait a short interval, try `Create` again. Simple and
     always correct, just not instant.
   - **KV watch** (optional optimisation): see below.

```
owner A                      KV key "lock"                 waiter B
  | Create ------------------> created (rev 7)               |
  |                                                          | Create -> already exists
  |                                                          | wait (signal or short timeout)
  | renew ------------------> rev 8                          | Create -> already exists
  | dispose: purge(rev 8) ---> deleted -------------------> watch fires (or timeout elapses)
  |                                                          | Create -> created
```

## Acquire

`Create(key)` succeeds only if the key does not exist; that single atomic operation is the whole mutual
exclusion. "Already exists" is an expected outcome, handled as a result, not as an error.

```
loop:
    signal = observer.WaitFor(key)        // arm BEFORE trying, so a release in between is not missed
    if Create(key) succeeded: return handle
    wait at most `interval` for signal    // signal = fast path, timeout = safety net
    interval = min(interval * 1.5, max)   // NatsTransit: 100 ms growing to 1 s
```

Time limits:

- **Give up:** total time the caller is willing to wait. NatsTransit does it outside the loop with a linked
  token and `CancelAfter`, turning that cancellation into `TimeoutException` (caller's own cancellation stays
  `OperationCanceledException`).
- **Recheck:** the short per-iteration wait above. Because of it, a missed or late watch event costs at most
  one interval, never a hang.

## Handle

- On acquire, start the renewal loop with the revision returned by `Create`.
- Renewal rewrites the key. Better than what NatsTransit does today: renew with compare-and-swap on the
  remembered revision, so a lost lock (expired and taken by someone else) is **noticed** and can be reported to
  the owner (e.g. by cancelling a token). A plain `Put` silently steals the key back.
- Dispose cancels the loop and deletes/purges the key **conditional on the remembered revision**, so a late
  release cannot remove a lock that has meanwhile been taken over.

## KV watch (optional)

One watch for the whole bucket (not one per lock): metadata only, updates only. A dictionary
`key -> TaskCompletionSource` holds the waiters; on a delete/purge/expiry marker for a key the matching
source is completed and the waiter retries `Create` immediately.

Things to remember:

- It only makes waiters faster. Without it (or while it is being restarted) the looping timeout still works.
- Run it under a supervisor; it is a background loop that must not die silently.
- On shutdown cancel pending waiters, and make sure waiters registering after shutdown start cancelled.
- Expiry only produces a marker if the bucket is configured for it (`LimitMarkerTTL` with per-key TTL); don't
  rely on it, that is what the recheck is for.

## Bucket requirements

- `History = 1`: with more revisions, expiry of the newest one would reveal the previous (stale) value and the
  lock would look held by a long-gone owner.
- Per-key TTL variant: NATS Server 2.11+, `AllowMsgTTL`.
- NatsTransit uses `Memory` storage; fine if losing all locks on a server restart is acceptable (it usually is,
  holders re-acquire or time out), but it is a conscious choice.

## Guarantees and limits

- A **lease**, not a hard guarantee. A stalled owner (GC pause, partition) can lose the lock by expiry and still
  believe it holds it until its next renewal fails.
- **No fencing token.** If the critical section writes to a shared resource, keep it short relative to the TTL,
  or have the resource check the key revision.
- **Release is best effort.** It may already be expired or taken over; failure is ignored.
- **No fairness.** All waiters wake together and race on `Create`.
- Expiry is measured by the server, not by client clocks.
