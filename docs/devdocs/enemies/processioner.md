# Shooting processioner (`ShooterProcessioner`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `ShooterProcessioner`, `ShooterProcessioner_AngelVariation` / `EN16`, `EV23` |
| Handler | `ShooterProcessionerEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Paces and shoots at a seen target. Contact damage is applied to `Enemy.Target`. The angel variation creates its own `ChainedAngel`.

## Sync design

- **Authority:** vanilla; contact damage resolves against the local Penitent.
- **Followers:** behaviour skipped; BACK and CHARGING as SpecialState; shots replayed.
- The carried angel is not synced: each copy has its own.

## Open

- In-game test: [../TESTING.md](../TESTING.md) SP.1 to SP.3.
