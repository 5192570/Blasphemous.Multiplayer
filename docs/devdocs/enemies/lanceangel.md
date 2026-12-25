# Lance angel (`LanceAngel`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `LanceAngel` |
| Handler | `LanceAngelEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | local only |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Hovers, swings round a spline and dashes.

## Sync design

- **Authority:** vanilla.
- **Followers:** state machine off. SpecialState: wind-up, attacking. Each dash is relayed and run natively.

## Open

- In-game test: [../TESTING.md](../TESTING.md) LA.1 to LA.3.
