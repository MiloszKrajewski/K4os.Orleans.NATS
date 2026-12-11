# Proposal

## Why

There is no way to see the NATS providers (clustering, persistence, streaming) working together in a real multi-node
setup. `src/PlaygroundSilo` is a single-silo lock demo using localhost clustering, not NATS clustering, and
`docker/` holds only a placeholder compose file and a leftover Envoy config. A runnable demo makes regressions and
design problems visible (silo failover, gateway discovery, cross-silo calls) and is the reference for how to wire the
providers into a real project.

## What Changes

- Add a top-level `demo/` folder, deliberately outside `src/` and outside `K4os.Orleans.NATS.sln` and the Nuke build,
  with its own `Demo.sln`. It references the libraries in `src/` by project reference.
- Add a docker compose stack: one NATS server (JetStream enabled), 3 identical silos (same image, differing only by
  environment), N replicas of an API/client service, and Envoy distributing HTTP traffic across the API replicas
  (`docker compose up --scale api=3`).
- Add calculator grains: a stack-based calculator per grain key with `push`, `pop`, `peek`, `add`, `sub`, `mul`, `div`
  and `copy` (peek another calculator, then push the value here). State is persisted with NATS grain storage; grains
  publish operation events on a NATS stream that the API can expose.
- Add a minimal HTTP API (Orleans external client) exposing these operations, plus a way to see which silo served a
  call.
- Use NATS clustering for silos and NATS gateway discovery for the client (depends on `nats-gateway-list-provider`).
- Provide a portable `Configuration/` folder (POCOs and the code that applies them to Orleans options, with a single
  `Nats` section and optional per-feature overrides) that can be copied into a real project together with its
  `appsettings` sections. Reminders are not included.
- Replace the leftover `docker/envoy.yaml` and placeholder compose/Dockerfile (which targets .NET 8 while the projects
  are net10.0) with working ones under `demo/`.
- `src/PlaygroundSilo` is left as is.

## Capabilities

### New Capabilities
- `calculator-demo`: observable behaviour of the demo calculator grains and HTTP API (stack semantics, error cases such
  as pop/peek on empty stack and division by zero, persistence across silos, operation event stream).

### Modified Capabilities
<!-- None. -->

## Impact

- Code: new `demo/` tree (grains library, silo host, API host, shared configuration, Dockerfile, compose, Envoy).
  `docker/` placeholder files may be removed or superseded.
- Build: demo is excluded from the main solution and the Nuke build; a Paket/Docker restore strategy for the demo
  image is decided in design.
- Depends on: `nats-gateway-list-provider` for client gateway discovery.
- Out of scope: Reminders and GrainDirectory (both parked), changes to the library projects beyond what the gateway
  change delivers.
