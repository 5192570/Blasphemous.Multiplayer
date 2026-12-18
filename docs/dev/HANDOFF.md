# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q`. **Protocol 21** (rebuild the server after pulling).
- **Current goal:** the parry refactor (shared core), then execution, then the death, co-op and skill-hit plans.
- **Validated in multiplayer (user):** Fool, WheelCarrier, WaxCrawler family, stone thrower, cross crawler, Acolyte (both), Jumper (both), Walking tomb, Runner, Reek, Nun, Shield maiden, Firethrower, Flagellant (all three prefabs), Vicious dasher (B9, two-way parry), Menina, boomerang thrower, head thrower, Bishop, coward trapper, jar thrower, drowned corpse, bell carrier, roller (B17), axe roller (B18). Decor breakables and the Prie Dieu restore sync.
- **Shared helpers added this round:**
  - `EnemyShotTracker`: shared projectile destruction (rollers).
  - `PenitentFootprint`: guests are noticed by enemy sensors at the same range as the host (validated).
  - `EnemyParrySync`: the parry core. The Legionary is its first user.
- **B19 Legionary:** passed except three two-person items (host parry with guest hits, host hit during the guest's parry, guest leaving mid-parry); deferred until a second person can play. The parry core is cleared for the next port.
- **B20 vicious dasher on the parry core** (`fb505d5`): passed except the two-person items.
- **B21 new flagellant on the parry core** (`a1ff0e4`): partly tested (regression, death, mirror with a lethal riposte). Still to watch: the 2 s pause after a non-lethal riposte, the host parry. The guest-side flipped last attack frame was not seen again on later builds (user), with no targeted change: watch for it. Note: the riposte follows a parry automatically; only rarely does a parry end without one (user, seen on the new flagellant). The no-riposte recovery is watched only when it happens.
- **B22 old flagellant (`flagellantb`) on the parry core passed** (user), except the guest-leave item and the two-person items. Fixes found on the way: swing relay `f2dcc04`, destroyed-puppet guard `9ec2855`, sensor commitment `ed0a240`, puppet line of sight `511b74b`/`1195457`.
- **B23 shield maiden on the parry core passed** (user; `3f85819`).
- **B24 acolyte on the parry core passed** (user, `acolyte`; `8413bd0`); `acolyteb` and the log item still open. A ledge idle the user saw is vanilla (see B24). Last regular parry port; the WheelCarrier moves onto the core last, after the execution stage.
- **Mud crawler facing fixed** (`c2334d6`, user): crawlers wake on hearing or sight and turn to the guest first.
- **Old flagellant two-player stall: fixed (user, `511b74b`).** Cause found from the `dbg enemies` dump: its chase step tests line of sight on the Enemy layer, where the puppet's PvP hurtbox sits, so a puppet target was never in sight and it idled. Fix `49ceabe` broke the tree on spawn (FieldAccessException reading the private `agentCollider`; the access check covers methods only); `511b74b` reads fields via Harmony refs and disables the patch on any error (untested). `CheckLOS2DRemotePlayerPatch` ignores the puppet's own colliders (the VisionCone puppet patch uses the same filter). Any other tree using CheckLOS2D with the Enemy layer benefits too.
- **Retest later:** the bell carrier's wall crash with walls on both sides (B16).

## Parry and execution decisions (user)

Detail in [PARRY_EXECUTION_SYNC_PLAN.md](PARRY_EXECUTION_SYNC_PLAN.md), sections 6.4 and 6.5.

- A stagger opens every copy to every player's hits. A copy refuses hits only during the finishing move.
- The host keeps a set of parry owners; the mirror ends when the last owner ends or leaves.
- The host's own native parry wins: a guest report during it is ignored.
- There is no riposte experiment pass. Each port reads its riposte path first; the per-enemy notes are in 6.5.
- **Execution window, owner only:** only the window's owner acts on the enemy (the finisher prompt, or a hit after 0.5 s for a quick kill). Other copies ignore hits for the whole window. Protection ends on finish or kill, on window expiry, or when the owner leaves.
- Hard rules in [ENEMY_SYNC.md](ENEMY_SYNC.md) still apply. Never add timeout auto-recovery to a mirror.

## Next steps, in order

1. B24 acolyte results. Fix anything they show.
4. The execution stage (owner-only window), then the WheelCarrier onto the core last.
5. [DEATH_SYNC_PLAN.md](DEATH_SYNC_PLAN.md) D0, the co-op rules R0–R3 in [COOP_RULES_NOTES.md](COOP_RULES_NOTES.md), and S1/S2 in [SKILL_HIT_SYNC_PLAN.md](SKILL_HIT_SYNC_PLAN.md).

## Deferred

- Smoothness and latency: the roller's throw start is sometimes late on one screen, and the drowned corpse has a run-start lag.
- Hand-over leftovers: a mirrored walk or run is kept until the AI wakes.
- Retarget enemies when a player leaves: one harmless `NullReferenceException` was seen.
- PE02 world-reset broadcast.

## Diagnostics to remove later (user: track them, remove when done)

Debug-only code added while bug hunting. Remove, or gate behind a debug setting, before a release. Keep the list current when adding one.

- `[EnemyTargetDiag]` log lines in `EnemySyncGuards.cs` (sensor target switches, destroyed saved target reset, line-of-sight allowed) and in `EnemySync.TurnToward` (reach-rule switch). The patches themselves stay; only the logs go.
- Probes: `EnemyTierProbe`, `EnemyPrefabProbe`, `WheelCarrierVisualProbe`, `PenitentVisibilityProbe`.
- `[Footprint]` log in `PenitentFootprint` (the footprint logic stays).
- Keep (user): the debug console tools (`dbg immortal`, `spawn`, `dbg enemies` and the AI descriptions) stay in releases, for players reporting new bugs. Only the noisy logs and probes go.

## Tooling

A scratch compile harness (cloud session only) builds against the real game DLLs. It flags direct access to originally non-public members; use reflection for those.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Here are the B19 results.
