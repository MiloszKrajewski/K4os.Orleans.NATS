# Tasks

## 1. Shared membership reader

- [ ] 1.1 Extract the read path of `NatsMembershipTable` (directory read, member fetch with retry) into an internal reader class; verify the existing `MembershipTableShould` tests still pass unchanged (`dotnet test src/K4os.Orleans.NATS.Tests --filter "FullyQualifiedName~MembershipTableShould"`).
- [ ] 1.2 Make `NatsMembershipTable.ReadAll`/`ReadRow` use the reader; verify with the same test run.

## 2. Gateway list provider

- [ ] 2.1 Implement the provider (open existing bucket without creating it, select `Active` + gateway port > 0, build gateway URI, `IsUpdatable = true`, `MaxStaleness` from Orleans gateway options); verify tests for "Active silo is listed", "Silo not yet or no longer serving", "Silo without gateway", "No matching silos" and "Gateway differs from silo port" pass.
- [ ] 2.2 Add tests for current-membership scenarios ("Silo joins", "Silo leaves") and "Other cluster in the same bucket"/"Explicit bucket name"; verify they pass.
- [ ] 2.3 Add tests for failure scenarios: missing bucket (error names bucket, bucket still absent), NATS unreachable, cancellation; verify they pass.

## 3. Registration

- [ ] 3.1 Add `AddNatsGatewayList` primary method on `IServiceCollection` registering the provider and options; verify with a test that resolves `IGatewayListProvider` from a service collection.
- [ ] 3.2 Add the overloads in `HostingExtensions.overloads.cs` (`Action<NatsClusteringOptions>` variants, `AsDefault` variants, `IClientBuilder` variants); verify the project builds and an overload test per variant group compiles and resolves the provider.
- [ ] 3.3 Make options validation accept client configs (no TTL-only checks failing); verify with a validator test.

## 4. Documentation

- [ ] 4.1 Document client setup in the README (clustering section) with a minimal client snippet; verify the snippet compiles when pasted in a scratch project.
- [ ] 4.2 Add an entry to `CHANGES.md`; verify it is under the unreleased version heading.
