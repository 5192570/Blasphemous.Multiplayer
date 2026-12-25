# Floating ladies (`FloatingLady`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `MeltedLady` / `EN27`, `InkLady` / `EV18` |
| Handler | `FloatingLadyEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Teleport between the room's teleport points and shoot (projectile or beam), chaining attacks from the idle clips.

## Sync design

- **Authority:** vanilla.
- **Followers:** state switching, teleports, chained attacks and recoil skipped. SpecialState: teleported out. Attacks replayed at the nearest player on the facing side.

## Open

- In-game test: [../TESTING.md](../TESTING.md) FL.1 to FL.3.
