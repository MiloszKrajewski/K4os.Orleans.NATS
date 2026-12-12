## Context

The solution now builds on `net10.0` with Orleans 10.4.2 and NATS client 3.4.0 and all 43 tests pass, but only
Clustering and the shared utilities are tested. The 3.x KV client can set a TTL on create but not on update, so
Clustering renews entries by publishing directly to `$KV.<bucket>.<key>` with `Nats-TTL` and
`Nats-Expected-Last-Subject-Sequence` headers (`Internal/StoreExtensions.cs`). K4os.NatsTransit uses the same
technique and also validates the stream. Per-key TTL requires a bucket with `LimitMarkerTTL > 0` (which
enables `AllowMsgTTL`, and cannot be disabled afterwards) and must use `History = 1`; otherwise expiry of a
newer revision can reveal an older one.

## Goals / Non-Goals

**Goals:**
- Every published package has integration tests against a real NATS server.
- TTL assumptions are validated at startup with actionable errors.
- Clustering can ship (packable, documented), Release build is warning free.

**Non-Goals:**
- Implementing GrainDirectory or Reminders.
- Migrating from Paket to central package management.
- Making `LimitMarkerTTL` (5 min, hard-coded) configurable: separate future ticket.
- Full Orleans TestingHost cluster tests (provider-level tests are enough for this release).
- Changing public APIs of already released packages.

## Decisions

- **Validate, do not silently fix `History`.** Enabling TTL on an existing bucket is allowed by NATS and done
  through `CreateOrUpdateStoreAsync`; a bucket with `History > 1` is a configuration conflict, so initialization
  throws. Alternative: force-update history to 1; rejected because it purges data users chose to keep.
- **Shared validation helper in `K4os.Orleans.NATS`.** It needs `INatsKVStore`/stream info, so the core project
  gains a reference to `NATS.Client.KeyValueStore`; alternative of duplicating in Clustering rejected because
  `StoreLock` users and future providers need the same check.
- **Keep the direct-publish renewal extension** in Clustering rather than waiting for a client API; covered by
  the resurrection and wrong-revision tests so a future client upgrade is safe to adopt.
- **Test project reference all providers** and keeps using one `NatsConnectionFixture` (nats:2.11) per class.
  Persistence tests construct `NatsGrainStorage` directly with `INatsKVContext`; Streaming tests use the adapter
  and receiver directly. Alternative of TestingHost clusters rejected as slow and out of scope.
- **Warnings fixed at the source**: align nullability with Orleans 10 signatures; `NatsBuilder` gets the image
  constructor argument.
- **Clustering packaging** copies the `IsPublic`/`IsPackable` setup of Persistence and imports
  `PublicAssemblyProps`; SourceLink is automatic in the SDK so no package is added.

## Risks / Trade-offs

- [Core project gains a NATS dependency] → it is already always used with NATS packages; version aligned at 3.4.0.
- [Docker required for all tests] → already true; documented in CLAUDE.md.
- [Timing based TTL tests are flaky] → use 1-2 s TTLs with generous polling timeouts, not fixed sleeps.
- [Streaming semantics (ack wait, redelivery) depend on server timing] → configure short ack wait in tests.
- [Warnings-as-errors may expose more issues in Release/XML-doc mode] → run the Release build early in tasks.

## Migration Plan

Existing buckets created without TTL are upgraded in place on first start of the new Clustering version; this
is one-way. Persistence/Streaming buckets are unchanged. Rollback is by not publishing; no data migration.

## Open Questions

- ~~Version number~~ Resolved: all packages share one version (0.0.3); the release itself is not planned yet.
