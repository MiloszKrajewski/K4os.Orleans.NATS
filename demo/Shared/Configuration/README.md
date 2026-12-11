# Portable configuration

Copy this folder into your project (namespace `Demo.Configuration`) together with the `Silo` and/or `Client`
section of `appsettings.json` (see `appsettings.sample.json`).

- `Config.cs` - POCOs bound from `appsettings` (`SiloConfig` from section `Silo`, `ClientConfig` from section `Client`).
- `OptionsExtensions.cs` - `Apply(...)` extensions mapping the POCOs onto Orleans and K4os NATS provider options.
- `IpAddressResolver.cs` - finds the address to advertise (inside a container: the container IP).

One `Nats:Url` serves clustering, persistence and streaming. Set `Clustering:Url`, `Persistence:Url` or
`Streaming:Url` only when a feature should use a different NATS server. `Persistence:Serializer` is `Native`
(Orleans binary, default) or `Json` (readable in the bucket).

Usage:

```csharp
var config = builder.Configuration.GetSection("Silo").Get<SiloConfig>()!;
silo.Configure<ClusterOptions>(o => o.Apply(config.Cluster))
    .Configure<EndpointOptions>(o => o.Apply(config))
    .AddNatsClustering("Default", (NatsClusteringOptions o) => o.Apply(config));
```

Reminders are deliberately not covered. The folder needs `Microsoft.Orleans.Server`, `Microsoft.Orleans.Streaming`
and the `K4os.Orleans.*.NATS` packages.
