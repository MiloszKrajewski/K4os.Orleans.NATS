# ADR 0001: Membership table built on immutable rows and a CAS directory

- **Status:** Accepted
- **Scope:** `K4os.Orleans.Clustering.NATS` (`IMembershipTable` on NATS KV)
- **Related:** `openspec/changes/nats-membership-table-cow/`, `doc/research/design-membership-provider-nats-guid-cow-2026-04-30.md`

## Context

Orleans reads the membership table in several steps: it reads the table, decides something from it
(who is dead, who to vote against, which version to bump), and then writes using the `TableVersion`
and per-silo etag it obtained from that read. Those decisions are only correct when everything read
came from **one consistent moment**. NATS KV gives atomicity per key only. A table spread over many
keys (one per silo) can be read torn: silo A as it was before an update, silo B as it is after.

Earlier iterations (`vPrev1..3`) avoided tearing by keeping the whole cluster in one key. That made
every write, including every heartbeat, an O(N) read-modify-write with CAS retries.

## Decision

Split the table into **mutable pointers** and **immutable rows**:

| Key | Content | Mutability |
|---|---|---|
| `{cId}.struct.membership` | directory: `Version`, list of `{SiloAddress, EntryKey (GUID), CreatedAt}` | CAS-guarded, small; its NATS revision is `TableVersion.VersionEtag` |
| `{cId}.struct.silo.{addr}.{guid}` | silo row (status, start time, ...) | **written once, never modified in place** |
| `{cId}.alive.{addr}` | `IAmAliveTime` | unconditional last-writer-wins, own TTL |

1. **The directory read is the snapshot.** It names exactly which immutable row (GUID) represents each
   silo. Fetching those rows afterwards, in any number of steps, yields data that is consistent with
   that directory read, because rows referenced by it never change.
2. **A change is copy-on-write.** `InsertRow`/`UpdateRow` create a new row under a fresh GUID, then swap
   the GUID into the directory with one CAS. The CAS is the only commit point; the directory revision
   is the table version, the GUID is the per-silo etag.
3. **Replaced rows are not deleted.** They are re-written with a short TTL
   (`SiloEntryRefreshInterval`) and expire on their own. A reader holding an older directory can still
   fetch every row it references.
4. **Readers do not retry or re-read.** A row missing for a listed silo means the silo really was
   removed or expired; it is skipped.
5. **Heartbeats are outside the structure.** `UpdateIAmAlive` only writes the alive key (with
   `Nats-TTL`), never touching the directory or rows, so heartbeat load does not contend with CAS.

## Consequences

**Older data is acceptable, inconsistent data is not.** A reader may return a state that was replaced
a moment ago. That is fine: Orleans validates every write against the table version and etag it read,
so acting on slightly old data produces a failed CAS (`false`), never a wrong commit. What the design
guarantees is that a multi-step read never mixes two moments.

- Reads are O(N) parallel Gets with no retry logic; no read-time TOCTOU handling is needed.
- Writes are O(1) in cluster size: one new row plus one small directory CAS.
- Dead replaced rows are bounded by the number of `UpdateRow` calls within one
  `SiloEntryRefreshInterval` per silo (rare: status changes and suspicion votes only).
- A directory entry whose row is missing (expired or never completed) is treated as a dead silo
  created at `CreatedAt` and removed by `CleanupDefunctSiloEntries`.
- Per-key TTL requires NATS Server 2.11+.

## Rejected alternatives

- **Whole cluster in one key:** atomic, but O(N) writes and heartbeat contention (`vPrev3`).
- **Rows modified in place with per-row revisions:** reads of several rows can be torn; no single
  commit point.
- **Delete the old row immediately after the swap:** reintroduces torn/missing reads for any reader
  that read the directory just before the swap, and then needs retry-and-re-read logic in every reader.
- **Integer per-silo etag counter inside the row:** needs an extra Get on every `UpdateRow`; the GUID
  in the directory entry serves as etag for free.
