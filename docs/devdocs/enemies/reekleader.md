# Big Reek spawner (`ReekLeader`)

| | |
| --- | --- |
| Spawn targets | none (needs the room's `ReekSpawnPoint`s): `ReekLeader` / `EN18` |
| Handler | `ReekLeaderEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Stationary. `ReekLeaderBehaviour.OnUpdate` summons a Reek at a room `ReekSpawnPoint` every few seconds, up to 10 (6 once a player has come within 10). Its death makes the summons vanish.

## Sync design

- **Authority:** summons, choosing the point nearest its committed target, and announces each Reek under a `DEBUG|REEK|` ID in the head-spawn packet (no protocol change).
- **Followers:** the behaviour update is skipped; an announcement creates the Reek, marks its spawn point and plays the cast.
- **Summoned Reeks:** ordinary synced Reeks. Online they no longer vanish for being off one player's camera.

## Open

- A player who enters the room later does not get Reeks summoned before.
- In-game test: [../TESTING.md](../TESTING.md) RL.1 to RL.4.
