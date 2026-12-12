# calculator-demo Specification

## Purpose

Defines the observable behaviour of the demo calculator service (grains and HTTP API) that exercises NATS clustering,
persistence and streaming together in a multi-silo cluster.

## Requirements

### Requirement: Each calculator is an independent stack
The system SHALL keep one stack of decimal numbers per calculator key, and operations on one key SHALL NOT affect any
other key.

#### Scenario: Push and peek
- **WHEN** 5 is pushed to calculator "a" and "a" is peeked
- **THEN** the result is 5 and the stack still holds 5

#### Scenario: Keys are independent
- **GIVEN** calculator "a" holding 5
- **WHEN** calculator "b" is peeked
- **THEN** "b" reports an empty stack

### Requirement: Pop removes and returns the top value
The system SHALL remove the top value of the stack and return it.

#### Scenario: Pop
- **GIVEN** a stack holding 1 then 2 (2 on top)
- **WHEN** pop is requested
- **THEN** the result is 2 and the stack holds only 1

### Requirement: Arithmetic works on the two top values
The system SHALL implement add, sub, mul and div by removing the two top values, applying the operation, and pushing
the result, where the deeper value is the left operand and the top value is the right operand.

#### Scenario: Subtraction order
- **GIVEN** a stack where 10 was pushed, then 3
- **WHEN** sub is requested
- **THEN** the stack holds 7 only

#### Scenario: Division order
- **GIVEN** a stack where 12 was pushed, then 4
- **WHEN** div is requested
- **THEN** the stack holds 3 only

#### Scenario: Add and multiply
- **GIVEN** a stack where 2 was pushed, then 5
- **WHEN** add is requested, then 3 is pushed and mul is requested
- **THEN** the stack holds 21 only

### Requirement: Invalid operations fail without changing state
The system SHALL reject operations that cannot be performed with a client error response, and SHALL leave the stack
unchanged.

#### Scenario: Pop or peek on empty stack
- **GIVEN** an empty stack
- **WHEN** pop or peek is requested
- **THEN** the request is rejected as invalid and the stack remains empty

#### Scenario: Arithmetic with fewer than two values
- **GIVEN** a stack holding one value
- **WHEN** add, sub, mul or div is requested
- **THEN** the request is rejected and the stack still holds that value

#### Scenario: Division by zero
- **GIVEN** a stack where 8 was pushed, then 0
- **WHEN** div is requested
- **THEN** the request is rejected and the stack still holds 8 then 0

### Requirement: Copy duplicates another calculator's top value
The system SHALL implement copy as peeking the top value of another calculator and pushing it onto this one, leaving
the other calculator unchanged.

#### Scenario: Copy
- **GIVEN** calculator "a" with top value 9 and calculator "b" empty
- **WHEN** "b" copies from "a"
- **THEN** "b" holds 9 and "a" still holds 9

#### Scenario: Copy from empty
- **GIVEN** calculator "a" empty
- **WHEN** "b" copies from "a"
- **THEN** the request is rejected and "b" is unchanged

#### Scenario: Copy from itself
- **GIVEN** calculator "a" with top value 4
- **WHEN** "a" copies from "a"
- **THEN** the request completes and "a" holds 4 twice

#### Scenario: Mutual copy
- **WHEN** "a" copies from "b" while "b" copies from "a"
- **THEN** both requests complete (succeed or are rejected) without hanging

### Requirement: State survives silo loss
The system SHALL persist each stack, so that after the silo hosting a calculator is stopped the stack is available
again, with the same content, from another silo.

#### Scenario: Silo stopped
- **GIVEN** calculator "a" holding 1 and 2, activated on one of three silos
- **WHEN** that silo is stopped and "a" is peeked again
- **THEN** the result is 2 and the stack still holds 1 and 2

### Requirement: Any API instance reaches any calculator
The system SHALL let every API instance operate on every calculator, regardless of which silo hosts it.

#### Scenario: Different entry points
- **GIVEN** three API instances behind the load balancer
- **WHEN** a value is pushed through one instance and peeked repeatedly through the load balancer
- **THEN** every response returns that value

### Requirement: Responses identify the serving silo
The system SHALL include in each calculator response the identity of the silo that executed it, so the distribution
over silos is visible.

#### Scenario: Silo shown
- **WHEN** any calculator operation succeeds
- **THEN** the response names the silo that handled it

### Requirement: Operations are published as events
The system SHALL publish an event on a stream for every successful state-changing operation of a calculator, and the
API SHALL let a caller observe the events of one calculator as they happen.

#### Scenario: Event after push
- **GIVEN** a caller observing events of calculator "a"
- **WHEN** 5 is pushed to "a"
- **THEN** the caller receives an event describing a push of 5

#### Scenario: No event for rejected operation
- **GIVEN** a caller observing events of calculator "a" and an empty stack
- **WHEN** a pop is rejected
- **THEN** no event is delivered for it

### Requirement: Demo environment starts with one command
The system SHALL start the complete environment (NATS, three silos, scalable API instances, load balancer) with one
compose command, and the API instances SHALL discover silos only through NATS.

#### Scenario: Cold start
- **WHEN** the compose stack is started on a machine with Docker
- **THEN** after startup the load balancer answers calculator requests and no silo address is configured in the API

#### Scenario: Scaled API
- **WHEN** the stack is started with three API replicas
- **THEN** requests through the load balancer are served by different API instances
