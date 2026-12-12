## 1. Resolve open questions (read Orleans sources)

- [x] 1.1 Decide liveness source for discovery (`ISiloStatusOracle` vs membership table) and record it in design.md
- [x] 1.2 Confirm who calls `UnregisterSilos` and how often

## 2. Foundations

- [x] 2.1 Replace `Class1.cs`; add options class, `Keys` helper (all key shapes), bucket creation with `LimitMarkerTTL` and `History = 1` using the two-step pattern
- [x] 2.2 Implement lease helper: acquire (`TryCreate` with TTL), renew (revision-checked), `Complete(cooldown)`, `Release()`
- [x] 2.3 Tests for `Keys` (unusual characters, wildcard prefixes) and lease helper (contention, crash expiry, fencing, cooldown)

## 3. Directory

- [x] 3.1 `Register` with index-first write order and loser cleanup
- [x] 3.2 `Lookup`, `Unregister` (revision-checked, then index), `Register(address, previous)`
- [x] 3.3 Tests: concurrent register, stale unregister, repeated unregister, no expiry, odd identifiers

## 4. Registry and cleanup

- [x] 4.1 Lazy `i.<silo>` creation in `Register` via an in-memory set of ensured silos
- [x] 4.2 `UnregisterSilos` creating `d.<silo>`
- [x] 4.3 Janitor sweep of one `d` under `l.d.<silo>` (shuffle, jitter, one silo per tick)
- [x] 4.4 Fast discovery over `i.>` under `l.i` with liveness check and two-run rule for unknown silos
- [x] 4.5 Full scan over `s.>` under `l.s` repairing missing `i`
- [x] 4.6 Tests: dead silo cleanup, re-registered grain kept, interrupted sweep, live silo untouched, missed unregister, two janitors, crashed worker

## 5. Hosting and wrap-up

- [x] 5.1 `AddNatsGrainDirectory*` extensions and the 7 overloads in `HostingExtensions.overloads.cs`
- [x] 5.2 Add project to the solution, wire into the demo silo (`demo/Calc.Silo`; the former `PlaygroundSilo` no longer exists)
- [x] 5.3 Update `CLAUDE.md` project table (Parked → Active) and link the research note
