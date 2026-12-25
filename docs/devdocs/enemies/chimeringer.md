# Bell ringer (`ChimeRinger`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `ChimeRinger` / `EV13` |
| Handler | `ChimeRingerEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Stationary. Rings on a timer; a clip event sets off the scene traps.

## Sync design

- **Authority:** vanilla; each ring is relayed.
- **Followers:** timer off; a replayed ring sets off their own traps.

## Open

- In-game test: [../TESTING.md](../TESTING.md) CR.1.
