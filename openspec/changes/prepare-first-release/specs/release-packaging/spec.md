## ADDED Requirements

### Requirement: Packable projects are exactly the implemented ones
`K4os.Orleans.NATS`, `.Persistence.NATS`, `.Streaming.NATS`, `.Streaming.NATS.Client`, `.Streaming.NATS.Silo`
and `.Clustering.NATS` SHALL be packable with common package metadata; `.GrainDirectory.NATS` and
`.Reminders.NATS` MUST NOT be packable.

#### Scenario: Pack
- **WHEN** the release build packs the solution
- **THEN** six packages are produced and none for GrainDirectory or Reminders

### Requirement: Release build is warning free
A Release build with `IsReleasing=true` SHALL succeed with warnings treated as errors.

#### Scenario: Release build
- **WHEN** `dotnet build -c Release -p:IsReleasing=true` runs on the solution
- **THEN** it exits with code 0

### Requirement: Documentation reflects the release
`CHANGES.md` SHALL have an entry for the release listing every new package and `README.md` SHALL describe
installation, registration of each provider and the NATS Server 2.11+ requirement.

#### Scenario: README usage
- **WHEN** a reader opens `README.md`
- **THEN** it contains registration examples for storage, streaming and clustering and no "TBD" placeholders
