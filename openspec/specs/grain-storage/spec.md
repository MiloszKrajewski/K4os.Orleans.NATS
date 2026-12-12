# grain-storage Specification

## Purpose

Persists Orleans grain state in a NATS KV bucket, using the KV revision as ETag for optimistic concurrency.

## Requirements

### Requirement: Grain state round trip
The storage provider SHALL persist grain state in a NATS KV bucket and return it on read.

#### Scenario: Write then read
- **WHEN** state is written for a grain and then read back
- **THEN** the returned state equals the written state and `RecordExists` is true

#### Scenario: Read of unknown grain
- **WHEN** state is read for a grain that was never written
- **THEN** the state is default, `RecordExists` is false and the ETag is null

### Requirement: ETag is the KV revision
The provider SHALL use the KV revision (as `ulong.ToString()`) as the ETag and enforce optimistic concurrency.

#### Scenario: Write with stale ETag
- **WHEN** state is written with an ETag that is not the current revision
- **THEN** `InconsistentStateException` is thrown and stored state is unchanged

#### Scenario: Successive writes
- **WHEN** state is written twice with the ETag returned by the previous write
- **THEN** both writes succeed and ETags increase

### Requirement: Clear removes state
The provider SHALL remove stored state on clear, subject to the ETag check.

#### Scenario: Clear then read
- **WHEN** state is cleared with the current ETag and then read
- **THEN** the grain reads as not existing

#### Scenario: Clear with stale ETag
- **WHEN** clear is called with a stale ETag
- **THEN** `InconsistentStateException` is thrown

### Requirement: Identifiers are encoded
Grain identifiers SHALL be Url64-encoded so that any grain key (spaces, slashes, unicode) forms a valid NATS key.

#### Scenario: Unusual grain key
- **WHEN** state is written for a grain whose key contains spaces, `/` and non-ASCII characters
- **THEN** write and read succeed
