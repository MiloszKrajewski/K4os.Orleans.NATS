# nats-grain-directory Specification

## Purpose

Stores the Orleans grain directory in a NATS KV bucket so that grain placement is persistent and shared outside silos, with exactly one registered activation per grain.

## Requirements

### Requirement: Single activation per grain
The system SHALL keep at most one registered address per grain ID. Registering a grain that already has an entry MUST NOT overwrite it and MUST return the address that is actually registered.

#### Scenario: First registration wins
- **GIVEN** no entry for grain G
- **WHEN** silo A registers address A1 for G
- **THEN** the call returns A1 and a lookup of G returns A1

#### Scenario: Concurrent registration
- **GIVEN** no entry for grain G
- **WHEN** silo A and silo B register G at the same time
- **THEN** both calls return the same address, and exactly one of the two addresses is stored

#### Scenario: Registration of an existing grain
- **GIVEN** G is registered at A1
- **WHEN** silo B registers B1 for G
- **THEN** the call returns A1 and the stored entry is unchanged

### Requirement: Lookup
The system SHALL return the registered address for a grain, or nothing when the grain has no entry.

#### Scenario: Unknown grain
- **GIVEN** no entry for grain G
- **WHEN** G is looked up
- **THEN** the result is empty

### Requirement: Unregister is safe against stale callers
Unregistering an address SHALL remove the entry only if it still holds that address. A stale deactivation MUST NOT remove a newer activation.

#### Scenario: Matching address
- **GIVEN** G is registered at A1
- **WHEN** A1 is unregistered
- **THEN** a lookup of G returns nothing

#### Scenario: Entry already replaced
- **GIVEN** G was unregistered at A1 and registered again at B1
- **WHEN** A1 is unregistered again
- **THEN** a lookup of G still returns B1

#### Scenario: Repeated unregister
- **GIVEN** no entry for G
- **WHEN** any address of G is unregistered
- **THEN** the call completes without error

### Requirement: Replacing a known registration
Registering with a previous address SHALL remove the previous registration and register the new address, subject to the single-activation rule.

#### Scenario: Move after failed activation
- **GIVEN** G is registered at A1
- **WHEN** B1 is registered for G with previous address A1
- **THEN** a lookup of G returns B1

### Requirement: Entries never expire on their own
Grain entries MUST NOT be removed by time. An entry of a live activation SHALL stay until that activation is unregistered or its silo is cleaned up.

#### Scenario: Long-lived activation
- **GIVEN** G is registered and its silo is alive
- **WHEN** any amount of time passes with no unregister
- **THEN** a lookup of G still returns its address

### Requirement: Arbitrary grain identifiers
The system SHALL accept grain IDs and silo identifiers with any characters.

#### Scenario: Unusual characters
- **GIVEN** a grain ID containing dots, slashes, spaces and non-ASCII characters
- **WHEN** it is registered and looked up
- **THEN** the same address is returned

### Requirement: Hosting configuration
The provider SHALL be added to a silo through `AddNatsGrainDirectory*` extension methods, with the same overload set as the other providers.

#### Scenario: Registered as the grain directory
- **GIVEN** a silo configured with the NATS grain directory
- **WHEN** Orleans resolves its grain directory
- **THEN** it uses the NATS implementation
