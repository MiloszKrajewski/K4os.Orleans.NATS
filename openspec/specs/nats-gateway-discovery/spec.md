# nats-gateway-discovery Specification

## Purpose

Lets Orleans external clients discover the live gateways of a cluster whose membership is stored in NATS, so clients
need no static gateway list and follow silos as they join and leave.

## Requirements

### Requirement: Active silos with a gateway are listed
The system SHALL return, as client gateways, exactly the silos in the NATS membership data of the configured service
and cluster that have status `Active` and a non-zero gateway port.

#### Scenario: Active silo is listed
- **GIVEN** a silo registered in the membership table with status `Active` and gateway port 30000
- **WHEN** a client asks for the gateway list
- **THEN** the list contains one gateway for that silo

#### Scenario: Several active silos
- **GIVEN** three `Active` silos with gateway ports
- **WHEN** a client asks for the gateway list
- **THEN** the list contains three gateways, one per silo

#### Scenario: Silo not yet or no longer serving
- **GIVEN** silos with status `Joining`, `ShuttingDown`, `Stopping` and `Dead`
- **WHEN** a client asks for the gateway list
- **THEN** none of those silos is listed

#### Scenario: Silo without gateway
- **GIVEN** an `Active` silo registered with gateway port 0
- **WHEN** a client asks for the gateway list
- **THEN** that silo is not listed

#### Scenario: No matching silos
- **GIVEN** a membership table with no `Active` silo that has a gateway
- **WHEN** a client asks for the gateway list
- **THEN** the list is empty and no error is raised

### Requirement: Gateway address matches the silo registration
The system SHALL build each gateway address from the silo's registered network address, its registered gateway port
and its silo generation, in the form Orleans clients accept for gateways.

#### Scenario: Gateway differs from silo port
- **GIVEN** an `Active` silo with silo endpoint 10.0.0.5:11111, gateway port 30000 and generation G
- **WHEN** a client asks for the gateway list
- **THEN** the gateway points to 10.0.0.5:30000 with generation G

### Requirement: Gateway list reflects current membership
The system SHALL read current membership data each time the gateway list is requested, and SHALL NOT serve data
older than the previous request.

#### Scenario: Silo joins
- **GIVEN** a client that listed gateways while one silo was `Active`
- **WHEN** a second silo becomes `Active` and the client asks again
- **THEN** the list contains both silos

#### Scenario: Silo leaves
- **GIVEN** two `Active` silos
- **WHEN** one silo changes status to `Dead` and the client asks again
- **THEN** the list contains only the other silo

### Requirement: Same membership data as the silos
The system SHALL resolve the membership data location (service id, cluster id and bucket name) with the same rules as
the silo-side membership table, so a client configured like its cluster sees that cluster's silos and no others.

#### Scenario: Other cluster in the same bucket
- **GIVEN** silos of cluster "A" and cluster "B" registered in the same NATS server
- **WHEN** a client configured for cluster "A" asks for the gateway list
- **THEN** only silos of cluster "A" are listed

#### Scenario: Explicit bucket name
- **GIVEN** silos registered in a bucket named by explicit configuration
- **WHEN** a client configured with the same bucket name asks for the gateway list
- **THEN** those silos are listed

### Requirement: Read-only access
The system SHALL NOT create, modify or delete any membership data or NATS storage when discovering gateways.

#### Scenario: Bucket does not exist
- **GIVEN** a NATS server where the membership bucket does not exist
- **WHEN** a client asks for the gateway list
- **THEN** the request fails with an error naming the missing bucket
- **AND** the bucket is still absent afterwards

### Requirement: Failures are reported, not hidden
The system SHALL fail the gateway list request when membership data cannot be read, instead of returning an empty
list, so the client's connection retry policy applies.

#### Scenario: NATS unreachable
- **GIVEN** a NATS server that cannot be reached
- **WHEN** a client asks for the gateway list
- **THEN** the request fails with an error

#### Scenario: Cancellation
- **GIVEN** a gateway list request in progress
- **WHEN** the caller cancels it
- **THEN** the request stops and reports cancellation

### Requirement: Client registration and configuration
The system SHALL offer registration of this gateway discovery on an Orleans client, configured with the same options
type as the silo-side NATS clustering (server URL, bucket name, connector), and SHALL let the client's regular
gateway refresh period control how often the list is requested.

#### Scenario: Client with NATS discovery
- **GIVEN** a client registered with NATS gateway discovery and a cluster of three NATS-clustered silos
- **WHEN** the client starts
- **THEN** it connects through one of the silos' gateways and can call grains

#### Scenario: Client follows a restarted silo
- **GIVEN** a connected client and a cluster where one silo is stopped and started again with a new generation
- **WHEN** the client refreshes its gateway list
- **THEN** the new silo instance is among the available gateways
