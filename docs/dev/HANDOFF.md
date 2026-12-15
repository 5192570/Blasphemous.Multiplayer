# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (restarted from `main` after PR #7 merged).
- **Current goal:** sync more families, each tested in multiplayer with the debug spawner. Order agreed by difficulty: stone thrower → cross crawler → flagellant (assessment in [ENEMY_SYNC.md](ENEMY_SYNC.md#family-assessments-decompiled-code-not-tested)).
- **Last change:** debug spawns now receive the level-load player-spawn signal (fixes inert JarThrower/CowardTrapper and the JarThrower level-load NRE); ChimeRinger removed (needs the room's trap manager). Not yet re-tested. Earlier: `dbg` cheats and per-class placement, user-validated; tier 1 smoke test partly done (table in DEBUG_ENEMY_SPAWNING.md).
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Multiplayer test of `stoners` (checklist in the chat / ENEMY_SYNC.md) plus one WheelCarrier attack as a regression check.
2. Tier 1 offline smoke-test results; drop or demote failing targets.
3. Cross crawler adapter, then flagellant.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report the stone thrower multiplayer test and tier 1 smoke-test results.
