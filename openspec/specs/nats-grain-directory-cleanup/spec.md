# nats-grain-directory-cleanup Specification

## Purpose

Removes directory entries that belong to dead silos, finding dead silos even when nobody reports them, and coordinates the work across silos without any silo blocking on another.

## Requirements

### Requirement: Entries of unregistered silos are removed
When told that silos are dead, the system SHALL schedule removal of every entry that points at those silos, and SHALL eventually remove them, without blocking the caller.

#### Scenario: Dead silo reported
- **GIVEN** grains G1 and G2 registered at silo S, and G3 registered at silo T
- **WHEN** silo S is reported dead
- **THEN** eventually lookups of G1 and G2 return nothing and G3 still returns its address

#### Scenario: Grain re-registered elsewhere
- **GIVEN** G was registered at dead silo S and later registered at silo T
- **WHEN** cleanup of S runs
- **THEN** G still resolves to its address at T

#### Scenario: Cleanup repeated or interrupted
- **GIVEN** a cleanup of silo S was interrupted half-way
- **WHEN** cleanup of S runs again
- **THEN** it completes and leaves no entry pointing at S

### Requirement: Dead silos are found even when never reported
The system SHALL periodically compare silos that own entries with cluster membership and schedule cleanup for those that are dead. Silos that are live, or already scheduled, MUST NOT be scheduled.

#### Scenario: Missed unregister
- **GIVEN** silo S has entries and is dead in membership, and no cleanup was requested
- **WHEN** periodic discovery runs
- **THEN** S's entries are eventually removed

#### Scenario: Live silo untouched
- **GIVEN** silo S has entries and is active in membership
- **WHEN** periodic discovery runs
- **THEN** none of S's entries is removed

#### Scenario: Silo unknown to membership
- **GIVEN** silo S has entries and membership has no record of it
- **WHEN** discovery runs once
- **THEN** S is not yet scheduled; it is scheduled only if still unknown on a later run

### Requirement: Silos that register grains become discoverable
A silo that has registered at least one grain SHALL be known to periodic discovery without any separate startup step.

#### Scenario: First registration
- **GIVEN** silo S has never registered a grain
- **WHEN** S registers its first grain and later dies without being reported
- **THEN** periodic discovery finds S and its entries are eventually removed

### Requirement: Silos missing from the registry are repaired
The system SHALL periodically find silos that own entries but are neither registered nor scheduled, and register them so that normal discovery covers them.

#### Scenario: Missing registry entry
- **GIVEN** entries of silo S exist but S has no registry entry
- **WHEN** the periodic full scan runs
- **THEN** S has a registry entry afterwards

### Requirement: Crash leaves no unfindable garbage
An interrupted registration or unregistration SHALL leave at most entries that are harmless to lookups and that cleanup removes.

#### Scenario: Registration interrupted before primary entry
- **GIVEN** a silo failed after writing the index entry but before the primary entry
- **WHEN** the grain is looked up
- **THEN** the lookup returns nothing

### Requirement: Cleanup work is coordinated without blocking
Many silos MAY run cleanup at once. Each unit of work SHALL be taken by at most one silo at a time, and a silo that cannot take it MUST skip it instead of waiting.

#### Scenario: Two silos, same tombstone
- **GIVEN** two silos both want to sweep the cleanup of silo S
- **WHEN** both try to start
- **THEN** one sweeps and the other moves on to other work

#### Scenario: Worker crashes
- **GIVEN** a silo took a scan and crashed
- **WHEN** the short run period passes
- **THEN** another silo can take the scan

#### Scenario: Completed scan is not repeated soon
- **GIVEN** a scan completed successfully
- **WHEN** another silo tries to start it before the cooldown ends
- **THEN** it does not run

#### Scenario: Worker is superseded
- **GIVEN** a silo's hold on a scan expired and another silo took over
- **WHEN** the first silo tries to renew or complete
- **THEN** it fails and stops working on that scan
