# Orleans Journaling on NATS JetStream

Research notes, 2026-10-21. Knowledge only, no implementation.

Question: Orleans has a journaling library. Could NATS JetStream, with one subject per grain and rollup, back it? Which Orleans interfaces would need implementing, and how well do they map to JetStream?

Caveat: the repo's pinned Orleans version was not verified (grep of `paket.dependencies` returned nothing). Journaling is experimental (10.3.x-alpha), so check the version before relying on any of this.

## 1. What Orleans exposes

Package: `Microsoft.Orleans.Journaling`. It is experimental, and the API is still being renamed and split (PR #11319 renamed `IJournaledState` to `IStateMachine` and split the grain-facing API into `IDurableStateManager`).

The grain-facing side is not what we implement. That is `IDurableStateManager`, `DurableGrain`, and the durable dictionary, list, queue, set and value types, which write a log of entries. Only the storage underneath is ours to supply.

### Storage interfaces

| Interface | Required? | Role |
|---|---|---|
| `IJournalStorageProvider` | yes | One method, `CreateStorage(JournalId)`, returning an `IJournalStorage`. Registered via `AddJournalStorage<T>`. Named providers are selected with `[JournalStorageProvider("name")]`. |
| `IJournalStorage` | yes | `ReadAsync(consumer)`, `AppendAsync(seg)`, `ReplaceAsync(seg)`, `DeleteAsync()`, `IsCompactionRequested`. Also `CreateIfNotExistsAsync(metadata)`, `GetMetadataAsync`, `UpdateMetadataAsync(set, remove, expectedETag)`, which default to `NotSupported`. |
| `IJournalStorageCatalog` | optional | `ListAsync(prefix, minId, maxId, includeMetadata)` to enumerate journals. |
| `IJournalStorageConsumer` | callback | `Read(buffer, metadata?)`. Metadata carries `FormatKey`, `ETag`, `Properties`. |

### How the manager uses storage

- **Recovery** is one `ReadAsync`. The manager picks the replay format from `metadata.FormatKey`. If it differs from the configured format, the next write becomes a snapshot.
- **A write** is `AppendAsync` of pending entries. It becomes `ReplaceAsync` of a full snapshot when `IsCompactionRequested` is true, or when a format migration is pending.
- **Any exception on a write or delete** fences the manager and requests grain deactivation. A new activation re-reads from storage. This is the whole failure model.
- Metadata is only read by `JournaledStateManager`. It is never written there.

### Contract (enforced by `JournalStorageConformanceTests`)

- A segment is atomic, all or nothing. Reads return whole segments from one consistent version.
- A segment over a provider limit fails the whole call, and none of it becomes visible.
- Each storage instance holds a write precondition. It is set by the first read or create (an observed absence counts) and advanced by the instance's own successful writes. A write at any other version throws `InconsistentStateException`. Writing before any read or create throws `InvalidOperationException`.
- Appends must be non-empty. `ReplaceAsync` may be empty and means an empty journal.
- A timeout is indeterminate: the segment is applied entirely or not at all. A retry may report a conflict even though the first attempt committed.
- Metadata operations never touch the write precondition.
- Callers await each operation before starting the next on the same instance.
- The provider must not retain the `ReadOnlySequence` after the call returns.
- `$`-prefixed metadata property names are provider-owned. Callers cannot set or remove them.

### JournalId

- A `JournalId` is a single non-empty string.
- `FromGrainId` uses `grainId.ToString()` directly, with no escaping.
- `JournalId.Create(segments)` joins segments with `/`, each passed through `Uri.EscapeDataString`.
- It is hierarchical, with `IsPrefixOf`.

### Format and snapshot defaults

- The default format is JSON Lines (`[stateId, [command, operands...]]`, `\n` terminated).
- Journals with no format metadata are treated as legacy OrleansBinary.
- Volatile provider defaults: `MaxAppendsBeforeSnapshot` = 100, `MaxBytesBeforeSnapshot` = 1 MiB.

## 2. Mapping to NATS

```
 Orleans                          JetStream (one stream, e.g. JOURNAL)
 ───────────────────────          ─────────────────────────────────────────────
 JournalId                  ───▶  subject  journal.<provider>.<Url64(id)>
 AppendAsync(seg)           ───▶  publish, header Expected-Last-Subject-Seq = P
 ReplaceAsync(seg)          ───▶  publish, Expected-Last-Subject-Seq = P
                                         + Nats-Rollup: sub
 precondition P             ───▶  last sequence on that subject
 InconsistentStateException ───▶  pub-ack "wrong last sequence" error
 ReadAsync                  ───▶  ordered consumer, filter = subject, up to P
 IsCompactionRequested      ───▶  counters of msgs and bytes since last rollup

   seq: 10   14   15   16    <- subject journal.x.abc
       [snap][app][app][app]   ReplaceAsync => publish snapshot + rollup:sub
                               => stream now holds only [snap'] on that subject
```

Why it fits:

- **Segment atomicity** is free, because one segment is one message.
- **Compare-and-set** is `Nats-Expected-Last-Subject-Sequence`. P is the subject's last sequence, and the pub-ack returns the new one. This is the same revision-as-ETag approach the project already uses for KV and Orleans ETags.
- **A snapshot** is a rollup. The new message and the purge of earlier ones are one server operation, which is what `ReplaceAsync` promises. The stream stays bounded to the snapshot plus appends since.
- **Compaction counters** can be rebuilt during the read (count messages and bytes after the snapshot), then incremented on each append.
- **Indeterminate timeouts** can be softened with `Nats-Msg-Id`. A retry inside the dedupe window (default 2 minutes) returns "duplicate" instead of a conflict. Orleans fences on any failure anyway, so this is an optimization.
- **Reading** needs a stable end:
  1. Get the last sequence on the subject (direct get, last-by-subject) as P.
  2. Consume to P.
  3. Re-check that the last sequence is still P. If it isn't, a rollup raced the read, so retry.
  4. A stale read is harmless, because the next write fails its CAS.

## 3. Where it gets awkward

1. **Snapshot size.** A rollup is a single message, capped by the server's `max_payload` (1 MB by default, configurable) and the stream's `max_msg_size`. Chunking a snapshot across messages doesn't work, because the rollup message would purge its own earlier chunks. Atomic batch publish (server 2.12+, stream flag `allow_atomic_publish`) looks like an escape hatch, but ADR-50 says:
   - Expectation checks run at commit, against the pre-batch state.
   - `Nats-Expected-Last-Sequence` is allowed only on the first message.
   - It is silent on rollup inside a batch.
   - Limits: 1,000 messages per batch, 50 in-flight batches per stream, and a batch is abandoned after 10 seconds idle.

   The simplest position is that a snapshot over the limit fails the whole call. That is within the contract, but it caps grain state size.

2. **Metadata and format key.** A journal with no format metadata is read as legacy OrleansBinary, so a JSON journal needs its `FormatKey` surfaced on read. In practice metadata is not optional for the new format. There are two options:
   - Put the format key and other metadata in headers on every data message. This is cheap and atomic with the data. "Exists" then needs an empty marker message, which is fine because only appends must be non-empty.
   - Keep a second subject, `...meta`, with its own CAS and ETag (the sequence). `UpdateMetadataAsync(expectedETag)` and "never touches the write precondition" map cleanly onto it.

   Headers alone cannot carry caller-owned `Properties`, which are updated independently of data. Likely outcome is both: format key in data headers, properties on a meta subject.

3. **Delete.** The purge API has no expected-sequence argument, so a subject purge is not conditional. The KV-style answer is a tombstone: a rollup message with a deleted marker plus the usual CAS. Reads treat the tombstone as "absent", and a later `CreateIfNotExists` starts over from it. The cost is one leftover message per deleted journal, unless a janitor reaps them.

4. **Catalog.** The contract has raw string prefix matching, including partial segments, plus ordinal min and max bounds. Following the project's rule of Url64-encoding whole IDs breaks server-side prefix filtering, because an encoded prefix is not a prefix of the encoded whole. The realistic implementation lists subjects and filters on the client after decoding. The catalog is optional, so it can be deferred.

5. **Subject cardinality.** One subject per grain means one per-subject index entry on the server. Fine at hundreds of thousands. Worth testing at tens of millions.

6. **Named providers.** Every silo must register the same provider names. Changing a grain type's provider needs a planned migration. Mapping a provider name to a subject prefix (or to a separate stream) is a decision for later.

## 4. Unverified (spike before trusting)

- **Stream settings for rollup.** The docs tie rollup to `MaxMsgsPerSubject`, which looks incomplete. Also check `allow_rollup_hdrs`, and whether `deny_purge` blocks rollup. KV streams are the reference to copy.
- **A zero expectation.** I believe `Nats-Expected-Last-Subject-Sequence: 0` means the subject has no messages, which is what "observed absence" needs. The docs don't define it.
- **Rollup together with an expectation.** I expect the check and the purge to apply in the same server step. The docs don't state it. Test it by racing two writers.
- **Rollup in atomic batches.** ADR-50 doesn't address it.
- **Format migration and `UpdateMetadataAsync`.** `JournaledStateManager` only reads metadata. I did not find where the format key is rewritten after a migration snapshot.
- **API stability.** `IJournalStorage` could change again before 10.x stabilizes.

## 5. Suggested de-risking

Write a small harness that drives a NATS-backed storage through the Orleans `JournalStorageConformanceTests`. Every in-repo provider runs that suite. If NATS passes, the mapping holds. Failures would point at the unknowns above. The project's tests already use Testcontainers for a real NATS server.

## Sources

- [Microsoft.Orleans.Journaling on NuGet (10.3.0-alpha.1)](https://www.nuget.org/packages/Microsoft.Orleans.Journaling/10.3.0-alpha.1)
- [dotnet/orleans PR #11319: separate durable state and journal APIs](https://github.com/dotnet/orleans/pull/11319)
- [dotnet/orleans PR #11486: durable RPC and the journaling fencing contract](https://github.com/dotnet/orleans/pull/11486)
- [Orleans.Journaling source directory](https://github.com/dotnet/orleans/tree/main/src/Orleans.Journaling)
- [Orleans.Journaling README](https://raw.githubusercontent.com/dotnet/orleans/main/src/Orleans.Journaling/README.md)
- [IJournalStorage.cs](https://raw.githubusercontent.com/dotnet/orleans/main/src/Orleans.Journaling/IJournalStorage.cs)
- [IJournalStorageConsumer.cs](https://raw.githubusercontent.com/dotnet/orleans/main/src/Orleans.Journaling/IJournalStorageConsumer.cs)
- [IJournalStorageCatalog.cs](https://raw.githubusercontent.com/dotnet/orleans/main/src/Orleans.Journaling/IJournalStorageCatalog.cs)
- [JournalId.cs](https://raw.githubusercontent.com/dotnet/orleans/main/src/Orleans.Journaling/JournalId.cs)
- [JournaledStateManager.cs](https://raw.githubusercontent.com/dotnet/orleans/main/src/Orleans.Journaling/JournaledStateManager.cs)
- [NATS JetStream publish headers reference](https://docs.nats.io/reference/jetstream/api/headers)
- [NATS ADR-50: JetStream batch publishing](https://raw.githubusercontent.com/nats-io/nats-architecture-and-design/main/adr/ADR-50.md)
- [Synadia: atomic batch publishing in NATS 2.12](https://www.synadia.com/blog/atomic-batch-publishing-nats-2-12)
