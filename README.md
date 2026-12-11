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

Grain directory and reminders are not implemented yet (and not published).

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

# Build

```shell
build
```

Tests start a real NATS server using Testcontainers, so Docker is required.
