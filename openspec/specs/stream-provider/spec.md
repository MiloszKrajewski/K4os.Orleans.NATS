# stream-provider Specification

## Purpose

Delivers Orleans stream events through NATS JetStream, with acknowledgement and redelivery semantics and configurable connection.

## Requirements

### Requirement: Events published to a stream reach subscribers
The stream provider SHALL deliver events queued through the adapter to a receiver of the same queue.

#### Scenario: Publish and receive
- **WHEN** a batch of events is queued for a stream id and the queue receiver is polled
- **THEN** the receiver returns a batch container holding those events in order for that stream id

#### Scenario: Empty queue
- **WHEN** the receiver is polled and nothing was published
- **THEN** it returns no batches without error

### Requirement: Delivered messages are acknowledged
The receiver SHALL acknowledge messages delivered to Orleans so they are not redelivered.

#### Scenario: Acknowledge after delivery
- **WHEN** a delivered batch is reported as delivered via `MessagesDeliveredAsync`
- **THEN** a subsequent poll does not return it again

#### Scenario: Unacknowledged message
- **WHEN** a batch is received but not reported as delivered and the ack wait elapses
- **THEN** it is redelivered

### Requirement: Configuration paths build a working provider
Silo and client configurators SHALL register the provider from either `NatsUrl` or a `Connector`.

#### Scenario: Connector overrides URL
- **WHEN** both `Connector` and `NatsUrl` are set
- **THEN** the connector's JetStream context is used
