# Chained angel (`ChainedAngel`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `ChainedAngel` |
| Handler | `ChainedAngelEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

A chain body that lunges at the local Penitent.

## Sync design

- **Authority:** the lunge is rerun with the same tweens, aimed at its chosen target.
- **Followers:** state machine off; lunges relayed, aimed at the player on the facing side.
- The angel carried by a processioner is not synced.

## Open

- In-game test: [../TESTING.md](../TESTING.md) CA.1 to CA.2.
