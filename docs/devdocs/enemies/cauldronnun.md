# Chain-pulling nun (`CauldronNun`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `CauldronNun` / `EV14` |
| Handler | `CauldronNunEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Stationary. Pulls its chain on a timer (spawner `DELAY`); a clip event sets off every `CauldronTrap` in the room.

## Sync design

- **Authority:** vanilla; each pull is relayed.
- **Followers:** timer off; a replayed pull sets off their own traps.

## Open

- In-game test: [../TESTING.md](../TESTING.md) CN.1 to CN.2.
