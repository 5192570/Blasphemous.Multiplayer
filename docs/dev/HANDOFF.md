# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (contains `main` plus PR #6's debug spawner commits).
- **Current goal:** finish the offline (single-player) debug enemy spawner. See [DEBUG_ENEMY_SPAWNING.md](DEBUG_ENEMY_SPAWNING.md#plan-to-finish-the-local-spawner).
- **Last change:** step 2 — crawler family targets; floor search for `-relative center` only (validated); `-scene` uses exact coordinates like an authored point; HP labels show authored `-scene x y`. Awaiting retest of label coordinates and crawler behaviour. Step 1 is validated.
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Validate the crawler family (step 2 checklist).
2. Optional placement helper (ground snap) only if needed in practice.
3. Then, separately designed: multiplayer coordination of debug spawns (see ENEMY_SYNC.md, "Future work").

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report step 2 (crawler family) results.
