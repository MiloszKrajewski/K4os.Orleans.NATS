## Context

Orleans `IMembershipTable` is the persistence layer for cluster membership — it stores which silos are alive, their status, and their last heartbeat time. The NATS KV store provides per-key optimistic concurrency (revision-based CAS), making it a natural fit.

Three previous iterations (vPrev1/2/3) were abandoned mid-implementation. vPrev3 (the most recent) used a single-blob strategy (entire cluster state in one key + separate heartbeat keys), which has O(N) write amplification and creates contention on `UpdateIAmAlive` since every heartbeat requires a CAS retry loop on the full cluster blob.

The NATS .NET client (v2.6.10) already uses per-key TTL in `StoreLock` (`TryCreateAsync` / `TryUpdateAsync` with `TimeSpan` TTL parameter), confirming client support for NATS Server 2.11+ per-key TTL.

## Goals / Non-Goals

**Goals:**
- Correct, complete `IMembershipTable` implementation passing Orleans membership protocol requirements
- O(1) directory CAS payload regardless of cluster size
- Zero contention on `UpdateIAmAlive` (independent per-silo key, no CAS)
- Automatic orphan cleanup via per-key TTL (no background sweep needed)
- Consistent with patterns established in `NatsGrainStorage` (options, hosting extensions, KV store creation)

**Non-Goals:**
- WatchedKV in-memory mirror (deferred to v2 — poll mode only in v1)
- StoreLock distributed lock (not needed in CoW strategy)
- Compatibility with vPrev1/2/3 NATS key layouts
- Supporting NATS Server < 2.11 (per-key TTL required)

## Decisions

### D1: GUID Copy-on-Write over single-blob (Strategy A)

Single-blob (vPrev3) stores the entire cluster as one key. Every `InsertRow`/`UpdateRow` rewrites O(N) bytes; every `UpdateIAmAlive` retries CAS on the full blob under contention.

CoW separates concerns: a small directory blob (O(1)) is the CAS point; each silo's data lives in its own keyed blob. The directory points to blobs by GUID — a new GUID is written before the directory CAS, so the CAS is the sole atomic commit point (equivalent to shadow paging).

Trade-off: `ReadAll` requires 1 + 2N Gets instead of 1. Mitigated by parallel fan-out and a future WatchedKV option that reduces this to zero round-trips.

### D2: Key hierarchy with `.` as separator

NATS KV uses `.` for wildcard subject matching (`prefix.>`). Using `.` throughout allows:
- `{cId}.struct.>` — single watch subscription covering directory + all silo blobs (critical for WatchedKV ordering guarantee)
- `{cId}.alive.>` — independent watch for heartbeat keys

All user-provided strings (serviceId, clusterId, siloAddress) are Url64-encoded before use as key components, ensuring no accidental `.` in key paths.

### D3: `struct.silo.{encodedAddr}.{guid}` over flat `struct.silo.{guid}`

The per-address prefix `struct.silo.{encodedAddr}.` enables safe orphan sweep during `CleanupDefunctSiloEntries`: `GetKeysAsync("{cId}.struct.silo.{encodedAddr}.>")` finds ALL blobs for a defunct silo (current + orphaned from failed CAS attempts). This is safe because defunct silos are not writing new blobs.

Flat layout (`struct.silo.{guid}`) has no safe way to identify orphans for a specific silo without a full bucket scan and cross-referencing against the directory — which has a race condition on freshly-written in-flight GUIDs.

### D4: Url64 encoding for SiloAddress in key paths

`SiloAddress.ToParsableString()` produces `ip:port@generation` (e.g., `10.0.0.1:11111@12345`), containing `.`, `:`, and `@` — all problematic in NATS key paths. Url64 (`ToNatsId()`) is the established project encoding convention, produces `[A-Za-z0-9_-]` output, and is already used for all other IDs. The canonical string form is preserved in JSON blobs for readability.

### D5: 7-day TTL + hourly refresh on silo blobs

Per-key TTL provides automatic orphan cleanup: a GUID blob from a failed CAS (no refresh loop, owner silo never owns it) expires after 7 days. The owning silo's `NatsMembershipTable` instance tracks its current GUID and revision, refreshing via `TryUpdateAsync(guid, data, revision, ttl=7days)` every hour — restarting the 7-day clock.

Alternative (no TTL, explicit delete only) leaks one blob per "CAS fail + orphan delete fail" double-failure, accumulating indefinitely. At 7 days, even leaked keys are bounded.

### D6: 2-hour TTL on alive keys, reset on each UpdateIAmAlive

`UpdateIAmAlive` is called every few seconds per silo. Each call is an unconditional write (last writer wins, no revision check) published with a `Nats-TTL` header of 2h, resetting the countdown. A dead silo's key expires 2 hours after its last heartbeat.

2 hours is >> the failure detection threshold (typically 90–180 seconds) so transient write failures don't cause false expiry. 2 hours is << a typical operational day, so dead silo keys don't linger indefinitely. Explicit deletion in `CleanupDefunctSiloEntries` is retained as defense-in-depth.

Because the write is unconditional, a deleted or foreign-modified alive key is simply overwritten on the next heartbeat; no revision is tracked.

### D7: Per-silo etag is the GUID of the silo blob key

Orleans' `UpdateRow(entry, etag, tableVersion)` validates the per-silo etag before committing a change. The NATS revision of the silo blob cannot serve as the etag because each `UpdateRow` writes a new GUID key (new revision, new key).

The GUID itself is the etag: it changes on every successful `InsertRow`/`UpdateRow`, and the directory entry (`DirectoryEntry.EntryKey`) always holds the current one. `UpdateRow` validates the supplied etag against `EntryKey` in the directory it has to read anyway, so no silo blob read and no counter field in the blob are needed. A rejected earlier design stored an integer `SiloEtag` counter in the blob; it required an extra Get per `UpdateRow` and was dropped.

### D8: ClusterId and ServiceId from ClusterOptions

`NatsClusteringOptions` does not redeclare Orleans-owned configuration. Both `ServiceId` (bucket name) and `ClusterId` (key prefix) are read from `IOptions<ClusterOptions>`, matching the `NatsGrainStorage` pattern.

## Risks / Trade-offs

- **TOCTOU in poll mode** — Between reading the directory and fetching silo blobs, a concurrent `UpdateRow` could CAS the directory and replace the GUID blob. The old blob is not deleted but re-written with a TTL of `SiloEntryRefreshInterval` (a blob not refreshed for that long is not current anyway), so a reader with a stale directory still finds it. Dead blobs per silo are bounded by the number of `UpdateRow` calls within one interval. No retry is needed: a blob missing for a listed silo means the silo was removed or expired, and reads simply skip it. See ADR `doc/adr/0001-membership-table-immutable-rows.md`.

- **NATS Server 2.11+ required for per-key TTL** — `TryCreateAsync`/`TryUpdateAsync` with `TimeSpan` TTL are already used by `StoreLock`, confirming .NET client support. Server version must be documented in README. Running against an older server will cause TTL parameters to be silently ignored (blobs persist forever).

- **UpdateRow requires 1 Get before the write** — Reading the directory validates both the table revision and the per-silo etag (current GUID); no silo blob read is needed. In WatchedKV mode (v2), this read is a zero-cost mirror lookup.

- **Orphan blob on double-failure** — A failed CAS (Step 2) immediately attempts to delete the orphaned GUID blob (Step cleanup). If that delete also fails, the blob leaks for up to 7 days. Not a correctness issue — the orphaned blob is never referenced by the directory.

## Migration Plan

No migration required — this is a new implementation with a new key layout. vPrev1/2/3 files remain in their subdirectories and do not interfere (they are excluded from compilation by namespace isolation, not build exclusion — verify no naming conflicts at integration time).
