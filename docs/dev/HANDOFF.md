# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (restarted from `main` after PR #7 merged).
- **Current goal:** sync adapters for more families (Flagellant proposed first), tested with the debug spawner; tier 1 offline smoke test still pending.
- **Last change:** debug-spawn sync (protocol 16) user-validated with Fool, WheelCarrier and crawlers. Target/sync table: [DEBUG_ENEMY_SPAWNING.md](DEBUG_ENEMY_SPAWNING.md#spawn-targets-and-sync).
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Tier 1 offline smoke test; drop or demote failing targets.
2. Per family: sync adapter, tested in multiplayer with the spawner (Flagellant first). Late-join replay and tier 2 flyers can follow.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report tier 1 smoke-test results; continue the next family sync adapter.
