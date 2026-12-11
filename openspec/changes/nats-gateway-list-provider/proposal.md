# Proposal

## Why

`K4os.Orleans.Clustering.NATS` provides only a membership table (`IMembershipTable`). Orleans external clients cannot
discover gateways from a membership table on their own: they need an `IGatewayListProvider`. Orleans' own Redis,
ADO.NET and Azure clustering packages ship both. Without it a client of a NATS-clustered cluster must use static
gateway lists, which defeats dynamic membership. This blocks the calculator demo (separate change `calculator-demo`),
which needs a real client talking to a 3-silo cluster.

## What Changes

- Add an `IGatewayListProvider` to `K4os.Orleans.Clustering.NATS` that reads the NATS membership table and returns the
  gateway endpoints of silos that are `Active` and expose a gateway.
- Add client-side registration (extension on `IClientBuilder`, plus the usual `HostingExtensions.overloads.cs` set)
  configured with the existing `NatsClusteringOptions`, so silo and client share one options type.
- Share one read-only membership reader between the table and the provider; honour the `MaxStaleness` and
  `IsUpdatable` contract of `IGatewayListProvider` (refresh cadence comes from the client's gateway refresh period).
- Add integration tests (Testcontainers, real NATS) next to `MembershipTableShould`.
- No change to the existing membership table behaviour.

## Capabilities

### New Capabilities
- `nats-gateway-discovery`: how Orleans clients discover live silo gateways from the NATS membership data, including
  which silos are returned, staleness and refresh behaviour, and client registration.

### Modified Capabilities
<!-- None: no specs exist yet; membership table behaviour is unchanged. -->

## Impact

- Code: `src/K4os.Orleans.Clustering.NATS` (new provider class, hosting extensions and overloads, options reuse),
  `src/K4os.Orleans.NATS.Tests` (new tests).
- Public API: additive only (new extension methods, new public provider type).
- Dependencies: none new; the client side needs `Microsoft.Orleans.Client`-level abstractions already transitively
  available. To be confirmed in design (whether a separate client package is needed or the existing one suffices).
- Unblocks: `calculator-demo`.
