# Protocol

Current version: **24** (`Blasphemous.Multiplayer.Common/Protocol.cs`). Client and server must match: **rebuild the server after pulling a version bump.**

## Message types (`Enums/NetworkType.cs`)

Base mod messages (0–13: position, animation, direction, scenes, skin, team, connection, intro, progress, attack, effect, ping, world reset) are not listed. Messages added for co-op:

| # | Type | Direction | Purpose |
| --- | --- | --- | --- |
| 14 | `EnemyDeath` | authority → scene | death commit |
| 15 | `EnemyHealth` | authority → scene | health |
| 16 | `EnemyHit` | authority → scene | hit cue (flash, hurt) |
| 17 | `EnemyPosition` | authority → scene | snapshot (position, facing, health, walking flag, SpecialState) |
| 18 | `PlayerImpact` | player → scene | hit impact effect on a player (position, effect kind, blood type, facing) |
| 19 | `EnemyAttack` | authority → scene | attack start to replay |
| 20, 21 | `DiagnosticControl`, `DiagnosticBatch` | both | shared diagnostics (`[SharedDiagMerged]`) |
| 22 | `SceneAuthority` | server → clients | who is each scene's authority, and the epoch |
| 23 | `EnemyDamageReport` | follower → authority | a follower's hit |
| 24 | `EnemyStateReport` | owner → authority | combat state 0/1/2 ([PARRY_AND_EXECUTION.md](PARRY_AND_EXECUTION.md)); also the drowned corpse's "sunk by a hit" |
| 25 | `EnemyExecutionStarted` | owner → scene | finisher presentation (any executable enemy) |
| 26 | `EnemyDebugSpawn` | client → server → scene | debug spawn (op 0) and clear (op 1) ([DEBUG_TOOLS.md](DEBUG_TOOLS.md)) |
| 27 | `BreakableBroken` | any → scene | decor breakable broken ([WORLD_SYNC.md](WORLD_SYNC.md)) |
| 28 | `EnemyHeadSpawn` | authority → scene | a head thrower's head, with its ID |
| 29 | `EnemyPropEvent` | both | enemy-dropped objects: op 0 spawned (authority), 1 broken (anyone), 2 guarded (legionary spin) |
| 30 | `PlayerLife` | both | co-op death: life state, revive progress, revive, Prie Dieu rest, game over, boss room entry, host ([DEATH.md](DEATH.md)) |
| 31 | `EnemyDeathCounts` | server → new player | how often each enemy has died, sent right after the intro (also when empty) |
| 32 | `EnemyRoster` | authority → one player | which enemies of the room are alive or dead, sent when that player enters it (`EnemyRosterSync`) |

Every enemy message identifies the enemy by scene, a spawn ID string, generation, epoch and revision. The server never interprets the spawn ID; it checks scene, authority and epoch. It does count committed deaths per scene and ID: a client counts generations itself, from zero, so one that joins later is given the counts. The counts are cleared when the last player leaves.

## Version history (from the docs; earlier bumps are in git history)

| Version | Change |
| --- | --- |
| 16 | `EnemyDebugSpawn` (26): multiplayer debug spawns |
| 17 | SpecialState cap raised from 0–2 to 0–7 (the jumper's phases 3–5 were silently dropped) |
| 18 | `EnemyHeadSpawn` (28): shared heads |
| 19 | `EnemyPropEvent` (29): shared coward trapper traps |
| 20 | SpecialState cap removed (the jar thrower used phases up to 11) |
| 21 | `EnemyPropEvent` op 2: a guest's guard of the legionary's spin |
| 22 | `PlayerLife` (30): co-op death |
| 23 | `PlayerLife` ops 5 and 6: boss room entry and the host |
| 24 | `EnemyDeathCounts` (31) and `EnemyRoster` (32): a game that rejoins matches the running session |
