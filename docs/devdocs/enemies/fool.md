# Prosylte (`Fool`)

| | |
| --- | --- |
| Spawn targets | `fool` (`Fool` / `EV11`) |
| Handler | `FoolEnemySyncHandler.cs` |
| Status | Validated (user): movement, HP, attacks and death, both scene-host directions |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

A walker driven by a behaviour tree (`FoolBehaviour`). `FoolBehaviour.OnUpdate` can restart the tree on its own, independently of `EnableBehaviourOnLoad`.

## Sync design

The first synced enemy and the reference shape for simple walkers.

- **Authority:** runs the tree; `SetTarget` writes `Fool.Target`.
- **Followers:** `EnableBehaviourOnLoad` off, tree and movement stopped, behaviour component disabled (the only way to keep it dormant), target set to the local Penitent. Snapshots set facing and the entity state; the walking flag plays `Walk`/`StopWalk` (not while Hurt).
- **Hits:** a remote hit sets facing and the Hurt state; the authority's reaction runs `Behaviour.Damage()` or `Behaviour.Death()`. `SyncHitOnDamage` is off.
- **Death:** `Behaviour.Death()`.

## History

- The first debug-spawn target (offline and online); spawns "as requested" (it settles itself).
