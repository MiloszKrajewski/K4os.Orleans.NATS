# Grain Directory on NATS KV

Design notes, 2026-12-11. Knowledge only, no implementation. `K4os.Orleans.GrainDirectory.NATS` is parked: Orleans' built-in distributed directory works well and needs no external store. This records the design so it does not have to be re-derived.

Orleans sources were read from the local mirror `../ThirdParty/orleans` and nats.net from `../ThirdParty/nats.net`.

## 1. What the directory does

It answers one question for the cluster: for a grain ID, which silo hosts its activation, if any? The contract is `IGrainDirectory` (`Orleans.Core.Abstractions/GrainDirectory/IGrainDirectory.cs`):

| Method | Required behaviour |
|---|---|
| `Register(address)` | Record an activation. One address per `GrainId`. If an entry exists, do not overwrite it. Return the address that is actually registered, which may be another silo's. |
| `Register(address, previousAddress)` | Replace a known earlier registration. The default implementation is `Unregister(previous)` then `Register(address)`. |
| `Unregister(address)` | Remove the entry, on deactivation. |
| `Lookup(grainId)` | Return the registered address, or `null`. |
| `UnregisterSilos(silos)` | Remove every entry that points at the given dead silos. The interface docs allow a no-op. |

`Register` is a race between silos. It needs an atomic create-if-absent. That is what gives the single-activation guarantee.

## 2. Mapping to NATS KV

NATS KV fits the contract directly:

- `Register` is `TryCreate`. If the key exists, read it and return the stored address.
- `Unregister` is a delete with a revision check, so a stale deactivation cannot remove a newer activation.
- `Lookup` is a get.
- Keys use `ToNatsId()` of the grain ID. The value is the serialized `GrainAddress` (`NatsSystemJsonSerializer`).

## 3. TTL is not used for correctness

Per-key TTL is the `Nats-TTL` header on a publish. It needs server 2.11+ and a bucket created with `LimitMarkerTTL > 0` (`AllowMsgTTL`) and `History = 1`. It is independent of `MaxAge`, which is bucket-wide and stays 0. The client only accepts a TTL on create (`INatsKVStore.cs`), so updates with a TTL use the header helper in `StoreExtensions.cs`.

A TTL on grain entries would be wrong. An entry that expires while its activation is alive allows a second activation. Keeping it alive means refreshing every grain's entry constantly. So grain entries and index entries have no TTL, and dead silos are handled explicitly (section 5). TTL is used only for leases.

## 4. Key layout

All keys are built by one `Keys` helper with one method per key type. Url64 never produces `.`, so the segment count is unambiguous and NATS wildcards work per level.

| Key | TTL | Role |
|---|---|---|
| `g.<grainId>` | none | Primary entry. Arbiter for single activation, used by `Lookup`. |
| `s.<siloId>.<grainId>` | none | Index of the grains a silo hosts. Lets a silo's grains be listed without scanning all grains. |
| `i.<siloId>` | none | Registry of silos that have registered grains. |
| `d.<siloId>` | none | Cleanup pending for a dead silo. |
| `l.d.<siloId>` | ~5 min run | Lease for sweeping one `d`. |
| `l.i` | ~10 min run, 1 d cooldown | Lease for the discovery scan over `i.>`. |
| `l.s` | ~1 h run, 30 d cooldown | Lease for the full scan over `s.>`. |

A lease key is `l.` plus the key or prefix it guards.

### Write order

The order is chosen so that a crash leaves only harmless garbage. An orphan **index** entry is harmless. An orphan **primary** entry would point at a grain that is not running and nothing would find it.

- **Register:** create the index entry, then `TryCreate` the primary. If the create loses the race, delete the own index entry and return the winner's address.
- **Unregister:** delete the primary with a revision check, then the index entry.

### `i.<siloId>`

There is no "silo first registered" signal in `IGrainDirectory`. So `Register` ensures `i.<siloId>` lazily for `address.SiloAddress`. An in-memory `HashSet` of silos already ensured means one `TryCreate` per silo per process and no NATS round trip afterwards. `TryCreate` on an existing key is ignored. This needs no lifecycle participant and no assumption about which silo address `Register` receives.

## 5. Dead silos and orphan cleanup

Without TTL, garbage is removed only by explicit cleanup, so it must be reliable.

### `UnregisterSilos(silos)`

Create `d.<siloId>` for each silo. The sweep is done later by the janitor (below), not inline.

### Sweep of one `d.<siloId>` (janitor)

1. List `s.<siloId>.>`.
2. For each entry, read `g.<grainId>`. Delete it with a revision check only if it still points at that silo and activation. If it points elsewhere, the grain was re-registered and is left alone.
3. Delete the index entry.
4. When `s.<siloId>.>` is empty, delete `d.<siloId>` and `i.<siloId>`.

Every delete is idempotent. Not-found and wrong-revision count as success.

### Discovery, for when `UnregisterSilos` is missed

- **Fast scan, over `i.>` (lease `l.i`, daily):** list the silos, exclude those that already have a `d`, and check the rest against membership (`ISiloStatusOracle` or the membership table; not yet checked in the sources). Create `d` for dead silos only. Live silos are excluded. An unknown silo needs to stay unknown across two runs before it is tombstoned.
- **Full scan, over `s.>` (lease `l.s`, monthly):** collect the distinct silos, and find any that appear in neither `i` nor `d`. Write `i` for them. Normal discovery then takes over. This guards against a missing `i` and is the only O(all grains) operation.

Together they give eventual cleanup. Any dead silo with index entries is found by discovery, and any started cleanup is finished from the `d` queue.

Known gap: a zombie silo that is declared dead but still running can register a grain after its `d` is deleted. That creates a new orphan, and the next discovery pass catches it. `Register` could read `d` to prevent it, but that costs a read on every registration, so it is not done.

## 6. Leases, without pods fighting

Many pods will run the janitor. No lease ever blocks. A pod does `TryCreate` with a TTL, and if that fails it moves on.

**Two-phase lease** (`l.i`, `l.s`):

| Phase | Key | TTL | Meaning |
|---|---|---|---|
| Idle | absent | | Time to run. The first pod to `TryCreate` wins. |
| Running | present | short | A pod is working and renews at about 1/3 of the TTL. |
| Cooldown | present | long | The last run succeeded. Nobody starts until it expires. |

1. Create the key with the short TTL and keep the revision.
2. Renew with a revision-checked update while working.
3. On success, update with the long TTL (cooldown).
4. If the pod crashes, the short TTL expires and any pod retries within that time.

The revision check also fences: if the lease expired and another pod took over, the old pod's update fails and it stops. Its failure to write the cooldown is ignored, because the work is idempotent. On a handled failure the key is not deleted, so the short TTL acts as a natural backoff.

`l.d.<siloId>` uses only the running phase. On success it is deleted, together with `d`.

**Spreading load:**

- The janitor lists `d.>`, shuffles it, and tries the lease on each entry in turn.
- The timer has random jitter.
- Process one silo per tick, or cap the delete rate.

A single lease helper covers all three: acquire with a run TTL, renew, then `Complete(cooldown)` or `Release()`.

## 7. Cost compared with the built-in directory

The built-in directory is in memory and distributed on a consistent ring, with no extra network hop. A NATS directory adds a round trip to every cold lookup, plus the janitor machinery above. It only pays off if the directory has to be persistent or shared outside the silos. Until that is needed, it stays parked.

## 8. Open points

- Check the membership API for the liveness check in discovery (`ISiloStatusOracle` versus reading the membership table).
- Confirm which Orleans component calls `UnregisterSilos`, and whether several silos call it for one membership change.
