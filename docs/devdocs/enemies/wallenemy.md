# Wall enemies (`WallEnemy`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `WallEnemy_L/R`, `RangedWallEnemy_L/R`, `WallEnemySnow_L/R` / `EN11`, `EV15` |
| Handler | `WallEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — (melee or projectile) |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Stationary. Attacks on a cooldown while the Penitent is in its collision sensor. It hides the climbable wall it sits on until it dies.

## Sync design

- **Authority:** a remote player in the sensor also counts as seen. Attacks are relayed.
- **Followers:** behaviour update skipped; replayed attacks hit or shoot on their own screen.

## Open

- In-game test: [../TESTING.md](../TESTING.md) WE.1 to WE.3.
