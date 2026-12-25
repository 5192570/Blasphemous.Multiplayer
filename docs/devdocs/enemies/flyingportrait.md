# Flying portrait (`FlyingPortrait`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `FlyingPortrait` |
| Handler | `FlyingPortraitEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | local only |
| Execution | off online |
| Reach rule | no |

## Vanilla

Hangs until it hears a player, then chases and strikes. Vanilla chases and faces the local Penitent only.

## Sync design

- **Authority:** also senses puppets; chases its chosen target.
- **Followers:** no state switching. SpecialState: awake, contact damage. Attacks replayed.

## Open

- In-game test: [../TESTING.md](../TESTING.md) FP.1 to FP.3.
