# Proposal

## Why

`K4os.Orleans.GrainDirectory.NATS` is an empty placeholder. Orleans' built-in distributed directory works well, so nothing needs it today. This change is for the day the directory has to be persistent or shared outside the silos. The design is already settled (`doc/research/grain-directory.md`), including the hard part: grain entries must not use TTL, so garbage left by dead silos has to be removed by explicit, reliable cleanup.

## What Changes

- Implement `IGrainDirectory` on NATS KV in `K4os.Orleans.GrainDirectory.NATS`: `Register` (atomic create-if-absent), `Register` with previous address, `Unregister` (revision-checked), `Lookup`, `UnregisterSilos`.
- Keep a per-silo index (`s.<silo>.<grain>`) and a silo registry (`i.<silo>`) next to the primary entries (`g.<grain>`), written in an order that leaves only harmless orphans after a crash.
- Add a background janitor that removes entries of dead silos: sweeps `d.<silo>` tombstones, discovers dead silos missed by `UnregisterSilos` (fast scan over `i.>`, full scan over `s.>`).
- Add a non-blocking lease helper (two-phase TTL: run, cooldown) so many pods never fight over cleanup.
- Add `AddNatsGrainDirectory*` hosting extensions following the project's overload convention.
- Move the project from "Parked" to "Active" in `CLAUDE.md` once implemented, and add it to the solution and tests.

## Capabilities

### New Capabilities
- `nats-grain-directory`: registering, looking up and unregistering grain activations in NATS KV with single-activation guarantee.
- `nats-grain-directory-cleanup`: eventual removal of entries left by dead silos, with lease-coordinated janitor.

### Modified Capabilities

## Impact

- Code: `src/K4os.Orleans.GrainDirectory.NATS` (replace `Class1.cs`), tests in `src/K4os.Orleans.NATS.Tests`, `PlaygroundSilo` optional wiring.
- Dependencies: NATS server 2.11+ (per-key TTL for leases); KV bucket with `LimitMarkerTTL > 0` and `History = 1`. No new packages.
- Docs: `CLAUDE.md` project table; research note stays as background.
- No change to existing providers.
