## Why

The solution builds on Orleans 10 / NATS client 3.x / net10.0 and the Clustering tests pass, but a first
release is not safe yet: Persistence and Streaming (already published as 0.0.1 / 0.0.2) have no automated
tests, Clustering cannot be packed, per-key TTL correctness relies on unvalidated bucket settings, and the
README is a placeholder.

## What Changes

- Validate bucket settings used for per-key TTL (`History == 1`, `AllowMsgTTL` on, NATS Server 2.11+) and
  fail with a clear error instead of an obscure NATS API error or silently resurrecting expired values.
- Add a regression test: renewing a key with a shorter TTL must not reveal the previous value after expiry.
- Add integration tests (Testcontainers, real NATS) for `K4os.Orleans.Persistence.NATS`: read, write, clear,
  ETag conflicts, id encoding.
- Add integration tests for `K4os.Orleans.Streaming.NATS`: publish, receive, acknowledge, sequence tokens.
- Make `K4os.Orleans.Clustering.NATS` packable (same packaging properties as other public projects) and add
  a `CHANGES.md` entry for it.
- Clear build warnings (Orleans 10 nullability mismatches, obsolete `NatsBuilder()` constructor in test
  fixture) so Release builds with `IsReleasing` (warnings as errors) pass.
- Write README usage: installation, per-provider registration, NATS Server 2.11+ requirement.
- Package `GrainDirectory` (implemented in the meantime); keep `Reminders` unpackable and documented as not implemented.

## Capabilities

### New Capabilities
- `kv-ttl-safety`: rules for buckets that use per-key TTL (history, TTL support, renewal without resurrection).
- `grain-storage`: observable behavior of the NATS KV grain storage provider (read, write, clear, ETag).
- `stream-provider`: observable behavior of the NATS JetStream stream provider (publish, receive, ack).
- `release-packaging`: which projects are packable, build with warnings-as-errors, changelog and README content.

### Modified Capabilities
<!-- none: openspec/specs/ is empty -->

## Impact

- Code: `K4os.Orleans.Clustering.NATS` (store creation/validation), `K4os.Orleans.Persistence.NATS` and
  `K4os.Orleans.Streaming.NATS` (nullability fixes, possibly small testability changes).
- Tests: `K4os.Orleans.NATS.Tests` must reference Persistence and Streaming projects; new test classes.
- Build/packaging: csproj and `PublicAssembly.props`, `CHANGES.md`, `README.md`.
- Dependencies: no new runtime dependencies. Tests may need `Microsoft.Orleans.TestingHost`-free, direct
  provider tests to stay light.
