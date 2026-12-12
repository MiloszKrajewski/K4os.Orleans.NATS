## 0.0.3 (2026/12/10)
* ADDED: K4os.Orleans.Clustering.NATS: use NATS KV Store as an Orleans membership table
* ADDED: K4os.Orleans.Clustering.NATS: `NatsGatewayListProvider` (`AddNatsGatewayList*`), gateway discovery for Orleans clients
* ADDED: K4os.Orleans.GrainDirectory.NATS: `IGrainDirectory` backed by NATS KV, with a janitor cleaning entries of dead silos
* ADDED: validation of KV buckets used with per-key TTL (message TTL enabled, `History == 1`, NATS Server 2.11+)
* ADDED: integration tests for Persistence and Streaming providers
* CHANGED: upgraded to Orleans 10, NATS client 3.4 and net10.0
* FIXED: K4os.Orleans.Persistence.NATS: `RecordExists` is now set on read, write and clear
* FIXED: lock handle disposed right after acquiring did not release the lock

## 0.0.2 (2025/11/15)
* ADDED: K4os.Orleans.Streaming.NATS: use NATS JetStream as a streaming provider for Orleans
* ADDED: K4os.Orleans.Streaming.NATS.Client: Streaming configuration for silo client 
* ADDED: K4os.Orleans.Streaming.NATS.Silo: Streaming configuration for silo itself

## 0.0.1 (2025/11/07)
* ADDED: K4os.Orleans.Persistence.NATS: use NATS KV Store as a grain state storage provider for Orleans
