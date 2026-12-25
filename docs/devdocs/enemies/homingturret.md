# Homing turret (`HomingTurret`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `HomingTurret` |
| Handler | `HomingTurretEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Static. Appears when it sees the player, charges and fires a homing shot.

## Sync design

- **Authority:** watches and aims at its chosen target.
- **Followers:** no detection. SpecialState: appeared, charging; the release clip fires the shot.
- Each copy's shot homes on its own player, so the two screens can differ.

## Open

- In-game test: [../TESTING.md](../TESTING.md) HT.1 to HT.2.
