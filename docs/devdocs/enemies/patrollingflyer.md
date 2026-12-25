# Patrolling flyers and cherub cages (`PatrollingFlyingEnemy`)

| | |
| --- | --- |
| Spawn targets | none (they need an authored patrol path): `CollectibleCherubCaptor` / `EV09`, `PatrollingFlyingEnemy` / `EV17`, `PatrollingFlyingEnemy_Cannon` / `EV29` |
| Handler | `PatrollingFlyingEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — (contact damage; the cannon flyer shoots) |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

`PatrollingFlyingEnemyBehaviour` moves along a Bezier spline on a timer (`_updateCounter`) and ignores players. `CrossCannon` (cannon flyer) fires on its own timer and turns 45 degrees after each volley. Death plays a clip whose state behaviour destroys the object. A cherub cage's `OnDeath` frees the cherub (flag, popup, achievement).

## Sync design

- **Authority:** runs vanilla. Each volley is relayed as `EnemyAttack`.
- **Followers:** the patrol timer keeps running but position and facing come from snapshots. SpecialState: patrol phase (bits 0-6), cannons turned (bit 7). The cannon timer is off.
- **Death:** `Behaviour.Death()` once. Players outside the room get a freed cherub through the existing `CherubHelper` progress sync.

## Open

- In-game test: [../TESTING.md](../TESTING.md) C.1 to C.4.
