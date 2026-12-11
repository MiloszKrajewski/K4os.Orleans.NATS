# Design

## Context

`NatsMembershipTable` (silo side) stores a `MembershipDirectory` key plus one blob key and one alive key per silo in a
KV bucket named from the service id. Its constructor requires `ILocalSiloDetails`, and it is a silo lifecycle
participant, so it cannot be instantiated in an external client. Its read path (`ReadDirectory`, `FetchAllMembers`,
`FetchMember`) is private to it. Orleans clients need an `IGatewayListProvider`; Orleans' own membership-based providers
return `Active` entries with a non-zero gateway (proxy) port, build the URI from the silo address host, the proxy port
and the silo generation, and report the client's gateway refresh period as their maximum staleness. See proposal.md.

## Goals / Non-Goals

**Goals:**
- A client-usable provider that needs only NATS access and `ClusterOptions` (service id, cluster id).
- One implementation of "read membership from NATS", shared by table and provider.
- Same options type and same key/bucket resolution as the silo.

**Non-Goals:**
- Writing to membership data from the client.
- Caching beyond what Orleans' own refresh period gives.
- Changing the stored data format or the membership table's behaviour.

## Decisions

**1. Extract a read-only reader; provider does not use `NatsMembershipTable`.**
Move the read path into an internal class (bucket store + cluster prefix -> list of entries and table version).
`NatsMembershipTable.ReadAll` / `ReadRow` call it; the provider calls it too. Alternative: construct the table in the
client with a fake `ILocalSiloDetails` - rejected: pulls in write paths, lifecycle and a refresh loop that a client
must not run.

**2. Provider opens the bucket, never creates it.**
Silos own bucket creation and its TTL configuration (`History = 1`, `LimitMarkerTTL`). A client creating or updating it
could silently change settings. A missing bucket raises an error naming it (spec: read-only access). Alternative:
`CreateOrUpdateStoreAsync` as the silo does - rejected for that reason.

**3. No own cache; `MaxStaleness` comes from Orleans gateway options.**
The proposal suggested reusing `ValueStream<T>`; on reflection it adds nothing: Orleans calls `GetGateways` only every
`GatewayOptions.GatewayListRefreshPeriod`, so each call reads fresh data (spec: current membership). `IsUpdatable` is
`true`. The proposal is corrected accordingly.

**4. Selection and address.** Keep entries with `Status == Active` and `ProxyPort > 0`; gateway address is
`SiloAddress.New(new IPEndPoint(entry.SiloAddress.Endpoint.Address, entry.ProxyPort), entry.SiloAddress.Generation)`
converted with `ToGatewayUri()` - verified against the Orleans documentation only in outline, confirm against the
Orleans 10.4.2 `MembershipTableGatewayListProvider` when implementing.

**5. Errors propagate.** NATS errors and cancellation propagate from `GetGatewaysAsync`; the client's
connection retry filter decides what happens. An empty list is returned only for a successful read with no matches.
Implement the token-aware `InitializeGatewayListProviderAsync` / `GetGatewaysAsync` members of the interface in the
referenced Orleans version.

**6. Registration.** Primary method `AddNatsGatewayList(IServiceCollection, string name, Action<OptionsBuilder<NatsClusteringOptions>>?)`
registering the provider as `IGatewayListProvider`, with overloads in `HostingExtensions.overloads.cs`. Deviation from
the project convention: the builder variants extend `IClientBuilder`, not `ISiloBuilder`, because the silo needs no
gateway provider. Naming follows the project's `AddNats*` rule. Options validation reuses the existing validator where
its checks apply (the TTL checks are irrelevant to clients and must not reject a client config).

**7. Tests.** Integration tests with Testcontainers: write membership with `NatsMembershipTable`, read with the
provider; plus one test with a real `IClusterClient` against silos is deferred to the `calculator-demo` change.

## Risks / Trade-offs

- [Client package pulls the server stack: `Clustering.NATS` references `Microsoft.Orleans.Server`] -> acceptable for
  now (one package, simple); revisit by splitting abstractions or lowering the reference if client-only apps complain.
- [Gateway Uri construction differs subtly from Orleans' own] -> compare with the Orleans implementation and cover
  with a scenario where silo port != gateway port.
- [Reader extraction touches the table's read path] -> existing `MembershipTableShould` tests must stay green and are
  the regression net.
- [Directory read plus per-silo blob reads on every refresh] -> small cluster sizes and a 1-minute default refresh;
  no caching until measured.

## Open Questions

- Whether the client package split (item 1 of risks) is worth doing before the first release.
