# kv-ttl-safety Specification

## Purpose

Ensures NATS KV buckets used with per-key TTL are safe: single revision per key, validated at startup, and renewal conditional on revision.

## Requirements

### Requirement: TTL buckets keep a single revision per key
Any KV bucket created or updated by a provider that writes entries with a per-key TTL SHALL be configured
with `History = 1`, so that an expired entry never reveals a previous revision of the same key.

#### Scenario: Membership bucket is created
- **WHEN** the membership table creates its bucket
- **THEN** the bucket has `History == 1` and message TTL enabled

#### Scenario: Renewal with a shorter TTL
- **WHEN** a key is written with a 60 s TTL and then renewed with a 1 s TTL, and 1 s elapses
- **THEN** reading the key reports it as missing and the original value is not returned

### Requirement: TTL support is validated with a clear error
A provider that needs per-key TTL SHALL verify that the bucket supports it (message TTL enabled,
`History == 1`) and MUST fail initialization with an error naming the bucket and the requirement
(NATS Server 2.11+) instead of surfacing a raw NATS API error later.

#### Scenario: Pre-existing bucket without TTL support
- **WHEN** the bucket exists with message TTL disabled and the provider initializes
- **THEN** the provider enables TTL where NATS allows it, otherwise throws `InvalidOperationException`
  mentioning the bucket name and NATS Server 2.11+

#### Scenario: Pre-existing bucket with History greater than 1
- **WHEN** the bucket exists with `History > 1`
- **THEN** initialization fails with an error naming the bucket and the `History == 1` requirement

### Requirement: TTL renewal is conditional on revision
Renewing an entry's TTL SHALL succeed only if the stored revision equals the expected revision.

#### Scenario: Renew with correct revision
- **WHEN** a lock holder renews its key using the revision it last wrote
- **THEN** the renewal succeeds and returns the new revision

#### Scenario: Renew after hijack
- **WHEN** another writer changed the key and the holder renews with the stale revision
- **THEN** the renewal fails with a wrong-last-revision error
