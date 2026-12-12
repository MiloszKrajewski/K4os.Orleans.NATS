## 1. TTL safety

- [x] 1.1 Add shared helper validating bucket (`AllowMsgTTL`, `History == 1`) with clear errors
- [x] 1.2 Use it in `NatsMembershipTable.CreateStore`; comment why `History = 1` and `LimitMarkerTTL` matter
- [x] 1.3 Use it in `StoreLock` on first use (or document the contract on the constructor)
- [x] 1.4 Test: renewal with shorter TTL does not resurrect previous value
- [x] 1.5 Test: renewal with stale revision fails with wrong-last-revision
- [x] 1.6 Test: bucket with `History > 1` and bucket without TTL are reported with clear errors

## 2. Persistence tests

- [x] 2.1 Reference Persistence project from the test project
- [x] 2.2 Tests: write/read round trip, read of unknown grain
- [x] 2.3 Tests: ETag conflicts on write and clear, successive writes
- [x] 2.4 Tests: clear then read, unusual grain keys (spaces, `/`, unicode)

## 3. Streaming tests

- [x] 3.1 Reference Streaming projects from the test project
- [x] 3.2 Tests: publish and receive in order, empty queue
- [x] 3.3 Tests: acknowledge on delivery, redelivery when not acknowledged
- [x] 3.4 Tests: configurators prefer `Connector` over `NatsUrl`

## 4. Warnings

- [x] 4.1 Fix nullability mismatches in Persistence (`NatsStorageOptions`, `NatsGrainStorage`)
- [x] 4.2 Fix nullability mismatches in Streaming (`NatsAdapter`, `NatsBatchContainer`)
- [x] 4.3 Fix PlaygroundSilo nullability warnings and the `NatsBuilder()` obsolete constructor in the fixture
- [x] 4.4 Resolve `Microsoft.OpenApi` NU1903 in PlaygroundSilo
- [x] 4.5 Verify `dotnet build -c Release -p:IsReleasing=true` is clean (incl. XML docs)

## 5. Packaging and docs

- [x] 5.1 Make Clustering packable (`IsPackable`, `IsPublic`, `PublicAssemblyProps`, XML docs)
- [x] 5.2 Confirm Reminders is not packable (GrainDirectory became a real component and is packable)
- [x] 5.3 Add `CHANGES.md` entry for the release
- [x] 5.4 Write README usage (install, register storage/streaming/clustering, NATS 2.11+ requirement)
- [x] 5.5 Run `./build.cmd` end to end and inspect produced packages
