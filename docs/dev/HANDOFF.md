# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (restarted from `main` after PR #7 merged).
- **Current goal:** widen the offline debug spawner by tier, then sync debug-spawned enemies. See [DEBUG_ENEMY_SPAWNING.md](DEBUG_ENEMY_SPAWNING.md#bulk-expansion-by-tier).
- **Last change:** tier 1 bulk pass — 29 self-contained ground enemies added as spawn targets after a room-dependency scan; floor search falls back to the `Floor` layer; compact `spawn help`. Awaiting the tier 1 smoke test. Steps 1–3 (Fool, WheelCarrier, crawlers, catalog, clear) are merged and validated.
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Tier 1 smoke test (DEBUG_ENEMY_SPAWNING.md, "Bulk expansion by tier"); drop or demote failing targets.
2. Multiplayer sync of debug-spawned enemies: one infrastructure step, proven with the Fool. Proposal and open decisions: [DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md).
3. Then per family: sync adapter, tested in multiplayer with the spawner. Tier 2 flyers can be added to the spawner alongside.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report tier 1 smoke-test results, then design debug-spawn sync with the Fool.
