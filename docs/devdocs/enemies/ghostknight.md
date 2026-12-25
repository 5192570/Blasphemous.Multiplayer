# Ghost knight (`GhostKnight`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `GhostKnight` |
| Handler | `GhostKnightEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | local only |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Fades in beside its target, lunges and fades out. A behaviour tree and a motion lerp; the sword hurts only during the lunge.

## Sync design

- **Authority:** vanilla. The tree is no longer stopped for good when the local player dies.
- **Followers:** tree stopped. SpecialState: visible, lunging. Contact is resolved while the authority lunges.

## Open

- In-game test: [../TESTING.md](../TESTING.md) GK.1 to GK.3.
