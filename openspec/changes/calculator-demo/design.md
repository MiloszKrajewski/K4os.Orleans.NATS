# Design

## Context

`src/PlaygroundSilo` (Web SDK, net10.0) is a lock demo using localhost clustering with NATS storage and streams, not
NATS clustering. `docker/` contains an unusable placeholder compose file, a .NET 8 Dockerfile and a leftover Envoy
config. Library projects take versions via Paket (`paket.dependencies`), while PlaygroundSilo uses inline
`PackageReference` versions. Providers each expose their own options (`NatsClusteringOptions`, `NatsStorageOptions`,
`NatsStreamingOptions`), each with its own `NatsUrl`. Requires change `nats-gateway-list-provider` for client
discovery. See proposal.md.

## Goals / Non-Goals

**Goals:**
- One-command environment showing clustering, persistence and streaming working across 3 silos and N APIs.
- A `Configuration/` folder that can be copied into a real project unchanged (plus appsettings sections).
- Demo changes nothing in `src/` beyond what the gateway change delivers.

**Non-Goals:**
- Reminders and GrainDirectory (parked).
- Production hardening (auth, TLS, observability beyond logs).
- Replacing `src/PlaygroundSilo`.

## Decisions

**1. Layout under `demo/`, separate solution.**
```
demo/
  Demo.sln
  docker-compose.yaml  Dockerfile  envoy.yaml
  Calc.Contracts/   grain interfaces, DTOs, events (used by silo and API)
  Calc.Silo/        silo host + grain implementations
  Calc.Api/         Orleans client + minimal API
  Shared/Configuration/   portable config (see 4)
```
Project references point at `src/*`. Not in `K4os.Orleans.NATS.sln`, so `dotnet build src/...` and Nuke are
unaffected. Alternative: add to the main sln - rejected, the demo has third-party packages (OpenAPI) and a Docker
concern the libraries should not carry. `Calc.Contracts` is separate so the API does not reference grain code.

**2. Calculator grain: `ICalculatorGrain : IGrainWithStringKey`.**
State is a `List<decimal>` persisted with storage provider `Default` after every mutation. Operations validate first
and throw a dedicated exception type before mutating, so rejected operations leave state untouched (spec). The API maps
that exception to HTTP 400 (not found is not a concept: any key is valid and starts empty). Responses carry a
`SiloAddress` string from `ILocalSiloDetails`.

**3. Copy semantics and deadlock.**
`Copy(otherKey)` calls `other.Peek()` then pushes locally. Grains are non-reentrant by default, so mutual copy
(a copies b while b copies a) would deadlock until Orleans' call timeout. Decision: mark `Peek` as
`[ReadOnly]`/`[AlwaysInterleave]` so peeking another grain's top never waits behind that grain's own pending call;
`Copy` itself stays non-reentrant. Copy from self is special-cased (peek locally, no grain call). Alternative: make the
whole grain `[Reentrant]` - rejected, it would allow interleaving of mutations and break stack consistency.

**4. Portable `Configuration/`.**
POCOs and the code applying them to Orleans/provider options live in the same folder and namespace
(`Demo.Configuration`), with no dependency on the rest of the demo:
`NatsConfig { Url, Bucket prefix optional }`, `ClusterConfig { ClusterId, ServiceId }`, `ListenConfig`,
`AdvertiseConfig`, and per-feature overrides (`Persistence`, `Streaming`, `Clustering`) that default to the single
`Nats` section. `Apply(...)` extension methods map them to `NatsClusteringOptions`, `NatsStorageOptions`,
`NatsStreamingOptions`, `ClusterOptions`, `EndpointOptions`, `ClusterMembershipOptions`, and client-side options.
Reminder-related config is not carried over. The inverted-looking `UseBinary` flag in PlaygroundSilo is replaced by an
explicit serializer choice (`Native`/`Json`), documented. Alternative: keep per-feature NATS endpoints only - rejected
to avoid repeating the URL three times. Config is bound from `appsettings` section `Silo` (silo) and `Client` (api).

**5. Silos: identical image, differences only via environment.**
Fixed container ports (silo 11111, gateway 30000) since containers have own IPs; `Advertise__Address` is resolved from
the container's IP at startup (the existing `IpAddressResolver` idea moves into `Configuration`), so no per-silo
environment values are needed beyond compose service name. Three services with the same definition are listed
(`silo-1..3`) or one service with `deploy.replicas: 3`; replicas chosen, if it works with `docker compose up` without
swarm - otherwise explicit services. Silos start after NATS is healthy (healthcheck on the monitoring port).

**6. API: Orleans client with NATS gateway discovery and stream subscription.**
`UseOrleansClient` with `AddNatsGatewayList` and `AddNatsStreams` (client side, `K4os.Orleans.Streaming.NATS.Client`).
Endpoints: `POST /calc/{key}/push` (body: value), `/pop`, `/peek`, `/add`, `/sub`, `/mul`, `/div`,
`/copy/{otherKey}`, `GET /calc/{key}/events` (server-sent events from the stream), `GET /whoami` (API instance name).
Alternative to verbs-as-paths: a single `POST /calc/{key}/ops` with an op field - rejected, paths are easier to
`curl` during a demo.

**7. Streaming.** Provider `Default`, one stream namespace `calc`, stream id = calculator key; grain publishes
`CalcEvent` after a successful mutation. Grain storage for `PubSubStore` is NATS storage, as in PlaygroundSilo.

**8. Envoy and compose.**
`envoy` listens on 8080 and routes to cluster `api` with `STRICT_DNS` on the compose service name, round robin;
`docker compose up --scale api=3`. Compose project exposes NATS monitoring and envoy admin only on localhost.
Alternative: compose-native load balancing via published ports - rejected, Envoy shows distribution and was the
original intent of the leftover file.

**9. Dockerfile: multi-stage, build context = repository root.**
Stage `build` uses `mcr.microsoft.com/dotnet/sdk:10.0`, copies the repository (project references need `src/`,
`Directory.Build.props`, `PublicAssembly.props`), publishes `Calc.Silo` and `Calc.Api`; runtime stages use
`mcr.microsoft.com/dotnet/aspnet:10.0` with `ARG PROJECT`. Demo projects use inline `PackageReference` versions (as
PlaygroundSilo does) so Paket is not needed in the image; referenced `src/` projects still need their own package
restore - verify early (task 1) whether Paket-managed projects restore in the container; fallback is to build outside
with Nuke and copy publish output. The old `docker/` files are removed.

## Risks / Trade-offs

- [Paket-restored `src/` projects may not restore in a plain `dotnet` Docker build] -> spike first (task 1.3); fallback
  to copying prebuilt output.
- [Silo addresses inside containers change on restart, leaving old generations as `Dead` entries] -> exactly the
  failover behaviour the demo wants to show; membership cleanup is the clustering provider's job, not the demo's.
- [Demo drifts from the libraries] -> project references plus a CI/manual `docker compose build` step in tasks.
- [Mutual copy semantics depend on `[ReadOnly]` interleaving] -> covered by a spec scenario and a test with a real
  in-process cluster.
- [NATS 2.11+ is required for per-key TTL] -> compose pins `nats:2.11` (as the test fixture does) with `-js`.

## Open Questions

- Replicas vs explicit `silo-1..3` services in compose (decided during implementation by what plain
  `docker compose up` supports).
