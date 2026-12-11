# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (contains `main` plus PR #6's debug spawner commits).
- **Current goal:** finish the offline (single-player) debug enemy spawner. See [DEBUG_ENEMY_SPAWNING.md](DEBUG_ENEMY_SPAWNING.md#plan-to-finish-the-local-spawner).
- **Last change:** step 1 — explicit target table, `spawn catalog`, `spawn clear`. It **compiles** (user build) but is **awaiting in-game testing** with the checklist in the spawning document.
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Collect the user's step 1 results and the `spawn catalog` log lines.
2. Add crawler targets (`WaxCrawler`, `MudCrawler`, `SewerCrawler`) one at a time using exact prefab/ID pairs from the catalog.
3. Optional placement helper (ground snap) only if needed in practice.
4. Then, separately designed: multiplayer coordination of debug spawns (see ENEMY_SYNC.md, "Future work").

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report step 1 test results / catalog lines, then add the next crawler target.
