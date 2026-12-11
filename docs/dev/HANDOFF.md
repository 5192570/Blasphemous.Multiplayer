# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (restarted from `main` after PR #7 merged).
- **Current goal:** prove multiplayer sync of debug-spawned enemies with the Fool; tier 1 smoke test still pending.
- **Last change:** debug-spawn sync infrastructure (protocol 16, `EnemyDebugSpawn` packet, server-assigned `DEBUG|n|target` IDs, `DebugEnemyRegistry`). Implemented, **not built or tested** in game. Late-join replay deferred. Steps 1–3 and the tier 1 target additions are on the branch; steps 1–3 are validated.
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Rebuild client **and** server (protocol 16) and run the test plan in [DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md#test-plan-both-clients-same-room), Fool first.
2. Tier 1 smoke test (DEBUG_ENEMY_SPAWNING.md, "Bulk expansion by tier"); drop or demote failing targets.
3. Then per family: sync adapter, tested in multiplayer with the spawner. Late-join replay and tier 2 flyers can follow.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report the debug-spawn sync test results (Fool first) and tier 1 smoke-test results.
