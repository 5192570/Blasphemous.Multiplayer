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
- **Awaiting test: B22 old flagellant (`flagellantb`) on the parry core** (`b928dbe`).
- **Awaiting test: B23 shield maiden on the parry core** (`3f85819`; also `ApplyParriedHit` now returns whether a hit ends the stagger). The same build covers B21–B23. Next port: the acolyte.
- **Open (user report, not yet investigated): mud crawler facing.** Pool layout `|--M>-----<M--|` (both facing the middle). If the guest reaches the pool first, the right crawler faces right (`M>`) on the host's screen: with the guest in the middle only the left one surfaces; the right one surfaces only when the guest goes past its right side, and may stick at the wall. It recovers once the host comes near. `WaxCrawlerEnemySyncHandler` (which backs the mud crawler, `mudcrawler`/EV08) has not changed recently, so the cause may be shared code or an older gap. Both screens show it (user screenshots), so it is the host's AI facing, not a display desync. Its tree (`WaxCrawlerBT`) senses with `CheckTrigger2D` on its hearing sensor, saves `Target`, turns to it, rises and crawls; its sensors are not registered with `RemoteTriggerSensorBridge`. Dump (host, user): all three crawlers faced Right, asleep, `seen=False heard=False`, target `_Cracky`, one with the guest on its left. Likely cause: the handler drove `Rise()` from the visual sensor only and never turned the crawler, while vanilla wakes on hearing and turns first; crawlers that start facing Right only turned when the host's own Penitent woke them. Fix `c2334d6` (untested): wake on hearing or sight, face the committed player first. If it still fails, `dbg enemies` now also shows each sensor's box and who is in it.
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

1. B20–B23 results (one build). Fix anything they show.
2. Port the acolyte (last, riskiest: it stops its tree and lerps toward the local Penitent on parry).
4. The execution stage (owner-only window), then the WheelCarrier onto the core last.
5. [DEATH_SYNC_PLAN.md](DEATH_SYNC_PLAN.md) D0, the co-op rules R0–R3 in [COOP_RULES_NOTES.md](COOP_RULES_NOTES.md), and S1/S2 in [SKILL_HIT_SYNC_PLAN.md](SKILL_HIT_SYNC_PLAN.md).

## Deferred

- Smoothness and latency: the roller's throw start is sometimes late on one screen, and the drowned corpse has a run-start lag.
- Hand-over leftovers: a mirrored walk or run is kept until the AI wakes.
- Retarget enemies when a player leaves: one harmless `NullReferenceException` was seen.
- PE02 world-reset broadcast.

## Tooling

A scratch compile harness (cloud session only) builds against the real game DLLs. It flags direct access to originally non-public members; use reflection for those.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Here are the B19 results.
