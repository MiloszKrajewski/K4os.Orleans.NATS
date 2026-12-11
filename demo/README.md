# Calculator demo

Stack-based calculators (one per key) running on three Orleans silos that use **NATS** for clustering, grain
persistence and streaming. A scalable HTTP API (Orleans client) finds the silos through NATS only, and Envoy
balances HTTP traffic across the API instances.

```
curl -> envoy :8080 -> api x3 --(gateways from NATS)--> silo-1..3 <--> NATS (JetStream)
```

## Prerequisites

Docker with Compose. The demo is independent of `src/K4os.Orleans.NATS.sln` (`dotnet build demo/Demo.sln`).

## Start

```shell
cd demo
docker compose up --build --scale api=3
```

## Walkthrough

```shell
B=localhost:8080/calc/a
curl localhost:8080/whoami                                              # different api each time
curl -XPOST -H 'Content-Type: application/json' -d 5 $B/push
curl -XPOST -H 'Content-Type: application/json' -d 3 $B/push
curl -XPOST $B/sub                                                      # 5 - 3 = 2
curl $B/peek                                                            # "silo" shows who served it
curl -XPOST localhost:8080/calc/b/copy/a                                # b copies top of a
curl -XPOST localhost:8080/calc/empty/pop                               # 400, stack is empty
curl -N $B/events                                                       # server-sent events of operations
```

Operations: `push` (body: number), `pop`, `peek` (GET), `add`, `sub`, `mul`, `div`, `copy/{otherKey}`.
Rejected operations (empty stack, division by zero) return 400 and change nothing.

Ready-made requests for VS Code (REST Client extension) are in [`calc.http`](calc.http).

## Failover experiment

1. Push a value, note the `silo` address in the response (it is the container IP).
2. Find the container: `docker inspect -f '{{.Name}} {{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' $(docker compose ps -q)`.
3. `docker stop calc-demo-silo-N-1`, then `curl $B/peek` again (retry for a few seconds): same value, other silo.
4. `docker compose up -d silo-N` brings it back; the APIs pick up the new gateway from NATS.

## Reusing the configuration

`Shared/Configuration/` is a self-contained folder (POCOs, `Apply` extensions, sample `appsettings`) that wires the
NATS providers from a single `Nats` section with optional per-feature overrides. See its README.

## Tests

`dotnet test demo/Demo.Tests` (grain tests run in-process; cluster tests need Docker for NATS).
