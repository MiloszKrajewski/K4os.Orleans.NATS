# Tasks

## 1. Scaffold and build pipeline

- [ ] 1.1 Create `demo/` with `Demo.sln`, `Calc.Contracts`, `Calc.Silo`, `Calc.Api`, `Shared/Configuration`, referencing `src/` projects; verify `dotnet build demo/Demo.sln` succeeds and `dotnet build src/K4os.Orleans.NATS.sln` is unaffected.
- [ ] 1.2 Add multi-stage `demo/Dockerfile` (build context = repo root, `ARG PROJECT`); verify `docker build` produces both silo and api images.
- [ ] 1.3 Spike: verify Paket-managed `src/` projects restore inside the Docker build; if not, switch to the prebuilt-output fallback and note it in design.md.
- [ ] 1.4 Remove the obsolete `docker/` files; verify nothing references them (`grep` for `docker/` in build scripts and docs).

## 2. Portable configuration

- [ ] 2.1 Implement `Shared/Configuration` (POCOs, `Nats` section with per-feature overrides, listen/advertise, serializer choice, container IP resolution) with `Apply` extensions for clustering, storage, streaming, endpoint, cluster and client options; verify with unit tests that a sample `appsettings` section yields the expected option values and per-feature overrides win.
- [ ] 2.2 Add sample `appsettings.json` sections for silo and client and a short README in the folder describing how to copy it; verify the folder compiles in isolation (copy into a scratch project).

## 3. Calculator grains

- [ ] 3.1 Define contracts (`ICalculatorGrain`, result DTOs, `CalcEvent`, rejection exception); verify build.
- [ ] 3.2 Implement stack operations push/pop/peek with persistence and validation-before-mutation; verify tests for "Push and peek", "Pop", "Keys are independent", "Pop or peek on empty stack" using an in-process test cluster.
- [ ] 3.3 Implement add/sub/mul/div with operand order and rejection rules; verify tests for subtraction/division order, add+multiply, fewer-than-two values, division by zero.
- [ ] 3.4 Implement copy (including self-copy and mutual copy without deadlock); verify tests for "Copy", "Copy from empty", "Copy from itself", "Mutual copy".
- [ ] 3.5 Publish `CalcEvent` on the stream after successful mutations only; verify tests for "Event after push" and "No event for rejected operation".

## 4. Silo host

- [ ] 4.1 Implement `Calc.Silo` using NATS clustering, `Default` and `PubSubStore` NATS storage and NATS streams from configuration; verify a local silo starts against a NATS container and registers in the membership bucket.
- [ ] 4.2 Add the silo identity (`ILocalSiloDetails`) to responses; verify "Silo shown" with an integration test.

## 5. API host

- [ ] 5.1 Implement `Calc.Api` Orleans client with `AddNatsGatewayList` and client-side streams (requires `nats-gateway-list-provider`); verify it connects to a locally running silo with no static gateways.
- [ ] 5.2 Implement the calculator endpoints, error mapping (rejection -> HTTP 400) and `/whoami`; verify with `curl` against a local silo that push/peek/add and an empty-pop 400 behave per spec.
- [ ] 5.3 Implement `GET /calc/{key}/events` as server-sent events; verify a `curl -N` session receives an event after a push.

## 6. Compose environment

- [ ] 6.1 Write `demo/docker-compose.yaml` (NATS 2.11 with JetStream and healthcheck, three identical silos, scalable API) and `demo/envoy.yaml` (round robin over `api` via DNS); verify `docker compose up --build --scale api=3` brings everything up and `curl localhost:8080/whoami` returns different API names across calls.
- [ ] 6.2 Verify "Different entry points" and "Silo stopped": push via the load balancer, stop the hosting silo container, peek again, value still returned from another silo.
- [ ] 6.3 Verify "Cold start" (no silo address configured in the API) by inspecting compose environment and logs.

## 7. Documentation

- [ ] 7.1 Add `demo/README.md` (prerequisites, one-command start, curl walkthrough, failover experiment, how to reuse `Configuration/`); verify the commands run as written.
- [ ] 7.2 Mention the demo in the root `README.md` and `CLAUDE.md` project table; verify links resolve.
