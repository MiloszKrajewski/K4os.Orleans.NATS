## Context

`K4os.Orleans.GrainDirectory.NATS` is an empty project (`Class1.cs`) referencing `NATS.Client.KeyValueStore`. Full background and reasoning: `doc/research/grain-directory.md`. This file records the decisions taken from it.

Constraints: NATS KV keys have a restricted charset (use `ToNatsId()`); per-key TTL needs server 2.11+, `LimitMarkerTTL > 0`, `History = 1`; the client accepts TTL only on create, so TTL updates use the header helper from Clustering's `StoreExtensions.cs`. Coding style from `CLAUDE.md` applies (short methods, NATS calls in small helpers, `TryXxx` APIs).

## Goals / Non-Goals

**Goals:** correct single-activation directory; guaranteed eventual cleanup of dead silos' entries; no pod ever blocks on another.

**Non-Goals:** replacing Orleans' built-in directory by default; caching in front of `Lookup`; preventing a zombie silo from registering after cleanup (accepted gap, caught by the next discovery).

## Decisions

1. **No TTL on grain or index entries.** An expiring entry of a live activation breaks single activation. TTL is used only for leases. `MaxAge` stays 0.
2. **Key layout** (one `Keys` helper; Url64 never contains `.`):
   `g.<grain>` primary; `s.<silo>.<grain>` per-silo index; `i.<silo>` silo registry; `d.<silo>` cleanup tombstone; leases `l.d.<silo>`, `l.i`, `l.s` (`l.` + guarded key).
3. **Write order.** Register: create index, then `TryCreate` primary; on loss delete own index and return winner. Unregister: delete primary with revision check, then index. Crash leaves only orphan index entries, which are harmless.
4. **`i.<silo>`** is written lazily in `Register`: an in-memory map of silos already ensured, so one `TryCreate` per silo per `RegistryRefreshInterval` (default 1 h) and no NATS round trip otherwise. The expiry restores an `i.<silo>` entry that disappeared while the silo is alive (e.g. wrongly swept), without waiting for the 30 d full scan. No lifecycle participant, and no assumption that `Register` gets the local silo's address (less code).
5. **`UnregisterSilos`** only creates `d.<silo>`; the janitor does the work.
6. **Janitor** per tick: list `d.>`, shuffle, try lease `l.d.<silo>` for entries until one is taken, sweep it (list `s.<silo>.>`, delete primary only if it still points at that silo and activation, delete index, then delete `d` and `i` when empty). All deletes are idempotent.
7. **Discovery.** Fast scan over `i.>` (lease `l.i`, ~10 min run / 1 d cooldown) excludes live silos and those with `d`, tombstones dead ones; an unknown silo must be unknown on two runs. Runs are on different silos and a day apart, so the first sighting is persisted in the value of `i.<silo>` (`UnknownSince`, revision-checked update) and cleared when the silo shows up in membership. Full scan over `s.>` (lease `l.s`, ~1 h run / 30 d cooldown) repairs missing `i`.
8. **Lease helper.** `TryCreate` with short run TTL, revision-checked renew at 1/3 TTL (also fences), `Complete(cooldown)` or `Release()`. Never waits. On handled failure the key is kept, so the run TTL is a backoff. Timers use jitter.
9. **Hosting.** `AddNatsGrainDirectory*` with the 7 overloads in `HostingExtensions.overloads.cs`; options hold bucket name, lease/cooldown durations, janitor interval.

## Risks / Trade-offs

- Every cold lookup costs a NATS round trip; only worth it when persistence or sharing is needed.
- Zombie silo can create an orphan after its `d` is gone → next discovery pass removes it.
- Liveness check depends on the membership API; wrong choice could tombstone live silos. Mitigation: mandatory check plus two-run rule; tested against a real membership table.
- Full scan is O(all grains), mitigated by 30 d cooldown.

## Resolved Questions

Read from `../ThirdParty/orleans`:
- **Liveness source:** `IClusterMembershipService.CurrentSnapshot.GetSiloStatus(silo)` (public; the same source `CachedGrainLocator` uses). `Dead` means dead; `None` means unknown to membership (two-run rule applies); every other status counts as live. Reading the membership table directly is not needed and would need provider-specific code.
- **`UnregisterSilos` callers:** `CachedGrainLocator.ListenToClusterChange` runs on every silo and calls `UnregisterSilos` on every registered directory for each membership change that contains dead silos. So one dead silo is reported by many silos, repeatedly: creating `d.<silo>` MUST be idempotent (`TryCreate`, an existing key is ignored) and cheap.
