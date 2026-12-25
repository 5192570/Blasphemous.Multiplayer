# Backlog

Known issues and deferred work that are not tied to one open test. Enemy-specific items live on the enemy's page; this page holds the cross-cutting ones and links to the rest.

## Open issues

| Issue | Evidence | Next step |
| --- | --- | --- |
| **Hand-over leftovers** in validated handlers: when a follower copy becomes the authority, the last mirrored walk stays on until its AI wakes (only once a target is in range or seen). Cross crawler, Nun, shield maiden, firethrower and Reek walk in place; the Runner runs in place with heavy contact damage. The new flagellant fixes itself within 2 s. Only visible while nobody is in range. | Code reading, untested | Same fix as `911c10d` (boomerang): call vanilla `StopMovement()` on promotion (the Runner also through its handler's stop). A drafted, compile-checked patch is in [patches/](patches/README.md) (the shield maiden hunk needs redoing). Waiting for the user's go-ahead, since these handlers are validated. |
| **The authority player's death freezes some enemies for everyone.** Vanilla `Penitent.OnDead` listeners stop the Runner for good and the vicious dasher, new flagellant and jumper; `EnemyAI` and the crawlers react to the local player being dead. On the authority's copies this stops them for the living teammate until the authority passes on. | Code reading, untested | Answered by the downed state ([architecture/DEATH.md](architecture/DEATH.md)). |
| **Penitence PE02 and the shared reset.** `PenitencePE02.OnLevelLoaded` calls `EnemySpawner.RespawnDeadEnemies()` on every scene load; `RespawnDeadEnemiesSync_Patch` broadcasts every call as a Prie Dieu reset, so a player with PE02 would reset a teammate's scene each time. | Code reading, not seen in play | User decision first: send the reset only from `PrieDieu` and keep the penitence's respawn local. |
| **Retarget when a player leaves:** one harmless `NullReferenceException` seen. | One log | Watch. |
| **Joining again freezes some enemies.** An enemy's generation (how often it died and came back) is only counted on each client and starts at 0 on connect. A game that restarts or reconnects while the other plays on counts from 0 again, so for enemies that already came back once the two sides refuse each other's snapshots, hits and deaths. | Found by reading, not seen in game | Work around it: restart both games and the server. Fix needs a design: the server or the scene authority tells a joiner the counts. |
| **A parry is not reported again when the scene authority changes.** With three or more players, a guest's running parry stays unknown to the new authority. Two players are not affected. | Found by reading, not seen in game | Report the parry again on the change, as `EnemyExecutionSync` does for an open window. |
| **WheelCarrier death blink** after an execution | User, still present | [enemies/wheelcarrier.md](enemies/wheelcarrier.md) |

## Deferred

- **Enemy smoothness** (user's choice to defer): followers trail by the 0.08 s interval plus ~55 ms smoothing plus the network; most visible on sudden sprints. Seen: the drowned corpse's run start (100–300 ms), a roller throw starting late on one screen. Candidate: velocity prediction in `EnemySync` for all followers; discuss before changing validated enemies.
- **Late-join replay of debug spawns** ([architecture/DEBUG_TOOLS.md](architecture/DEBUG_TOOLS.md#multiplayer-debug-spawns)).
- **Targeting tuning** (commitment duration, switch margin): the user called it a matter of preference; change only if asked.
- **Reach rule refinement** (idea, not coded): also count a player within the enemy's attack range as reachable, so a player just below a ledge but inside spear range is attacked as in vanilla (seen: the acolyte hit the guest from the ledge once the host left).
- **Prie Dieu restriction toggle** ([plans/COOP_RULES.md](plans/COOP_RULES.md)).
- **Other players' skills as visuals** (S3 in [plans/SKILL_HITS.md](plans/SKILL_HITS.md)).

## Ideas from the user (25 December)

Not started. Discuss before building.

- **Reviving costs a flask.** It uses one bile flask from the downed player, or from the reviver if the downed player has none. If a flask was used, the revived player gets full health; if neither has one, the revive still works with half health, as today.
- **A sound for getting up.** The reversed death animation is silent. It could get a temporary replacement sound.
- **A boss door like an invisible wall.** Today a gated door puts the player back a little way from it, floating slightly. The player should simply be stopped. Next iteration.

Minor findings from the Warden run, deferred by the user:

- Player names are drawn over the Holy Line cutscene after the Warden. The earlier blood-gathering scene is fine.
- A tutorial halt looks odd to the player who has not triggered it. May have changed now that popups do not pause.
- The cutscene on leaving through the teleport after the Holy Line plays only for the player who goes in. Left as it is: every player has to pass it.
- The Warden's death missed the slow motion of its black-and-white finish. Low priority unless it causes a desync.

## Diagnostics to remove before a release

Debug-only code added while bug hunting (user: track them, remove when done). Remove, or gate behind a debug setting. Keep this list current when adding one.

- `[EnemyTargetDiag]` log lines in `EnemySyncGuards.cs` (sensor target switches, destroyed saved target reset, line of sight allowed) and in `EnemySync.TurnToward` (reach-rule turn). The patches stay; only the logs go.
- Probes: `EnemyTierProbe`, `EnemyPrefabProbe`, `WheelCarrierVisualProbe` (but keep `DescribeClip`, used by presentation cleanup), `PenitentVisibilityProbe`.
- `[Footprint]` log in `PenitentFootprint` (the footprint logic stays).
- **Keep** (user): the debug console tools (`spawn`, `dbg immortal`, `dbg enemies` and the AI descriptions).
