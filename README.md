# K4os.Orleans.NATS

[![NuGet Stats](https://img.shields.io/nuget/v/K4os.Orleans.NATS.svg)](https://www.nuget.org/packages/K4os.Orleans.NATS)

[NATS](https://nats.io) providers for [Orleans](https://learn.microsoft.com/dotnet/orleans).

| Package                                | Purpose                                           |
|----------------------------------------|---------------------------------------------------|
| `K4os.Orleans.Persistence.NATS`        | Grain storage backed by NATS KV                   |
| `K4os.Orleans.Streaming.NATS`          | Stream provider backed by NATS JetStream          |
| `K4os.Orleans.Streaming.NATS.Silo`     | Silo configuration of the stream provider         |
| `K4os.Orleans.Streaming.NATS.Client`   | Cluster client configuration of the stream provider |
| `K4os.Orleans.Clustering.NATS`         | Membership table backed by NATS KV                |
| `K4os.Orleans.GrainDirectory.NATS`     | Grain directory backed by NATS KV                 |

Reminders are not implemented (NATS does not fit what Orleans expects from reminders) and not published.

# Requirements

* .NET 10, Orleans 10
* NATS Server **2.11+** with JetStream enabled (clustering uses per-key TTL, which first appeared in 2.11)

# Usage

## Grain storage

```shell
dotnet add package K4os.Orleans.Persistence.NATS
```

```csharp
siloBuilder
    .AddNatsGrainStorage("Default", options => options.NatsUrl = new Uri("nats://localhost:4222"))
    .AddNatsGrainStorage("PubSubStore", options => options.NatsUrl = new Uri("nats://localhost:4222"));
```

State is stored in a KV bucket (`BucketName`, derived from service id by default). ETag is the KV revision.
Use `Connector` to provide your own `INatsKVContext` (it takes precedence over `NatsUrl`).

## Streaming

```shell
dotnet add package K4os.Orleans.Streaming.NATS.Silo   # silo
dotnet add package K4os.Orleans.Streaming.NATS.Client # cluster client
```

```csharp
siloBuilder.AddNatsStreams("Default", options => options.NatsUrl = new Uri("nats://localhost:4222"));
clientBuilder.AddNatsStreams("Default", options => options.NatsUrl = new Uri("nats://localhost:4222"));
```

Use `Connector` to provide your own `INatsJSContext` (it takes precedence over `NatsUrl`).

## Clustering

```shell
dotnet add package K4os.Orleans.Clustering.NATS
```

```csharp
siloBuilder.AddNatsClusteringAsDefault(options => options.NatsUrl = new Uri("nats://localhost:4222"));
```

The membership bucket is created with `History = 1` and message TTL enabled. An existing bucket with `History > 1`
or without TTL support is rejected at startup with a descriptive error.

### Orleans client (gateway discovery)

External clients find live silos with the same package. `AddNatsGatewayListAsDefault` registers an
`IGatewayListProvider` that reads the membership bucket (read-only, it never creates it) and returns the gateways of
`Active` silos. It uses the same `NatsClusteringOptions` and the same `ClusterOptions` as the silos, so the client must
be configured with the same service id, cluster id and (optionally) bucket name.

```csharp
clientBuilder
    .Configure<ClusterOptions>(o => { o.ClusterId = "my-cluster"; o.ServiceId = "my-service"; })
    .AddNatsGatewayListAsDefault(options => options.NatsUrl = new Uri("nats://localhost:4222"));
```

The list is re-read every `GatewayOptions.GatewayListRefreshPeriod` (1 minute by default). If the membership data cannot
be read, the request fails and the client's regular connection retry policy applies.

## Grain directory

```shell
dotnet add package K4os.Orleans.GrainDirectory.NATS
```

```csharp
siloBuilder.AddNatsGrainDirectoryAsDefault(options => options.NatsUrl = new Uri("nats://localhost:4222"));
```

Entries of dead silos are cleaned up by a background janitor. Orleans' built-in directory remains the better default;
use this one only when the directory must be persistent or shared outside silos
(see [doc/research/grain-directory.md](doc/research/grain-directory.md)).

# Build

```shell
build
```

Tests start a real NATS server using Testcontainers, so Docker is required.

# Demo

`demo/` contains a runnable multi-node example (three silos, scalable API, Envoy, all on NATS) started with
`docker compose up --build --scale api=3`. See [demo/README.md](demo/README.md).
