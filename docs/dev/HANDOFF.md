# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (contains `main` plus PR #6's debug spawner commits).
- **Current goal:** finish the offline (single-player) debug enemy spawner. See [DEBUG_ENEMY_SPAWNING.md](DEBUG_ENEMY_SPAWNING.md#plan-to-finish-the-local-spawner).
- **Last change:** step 2 — crawler family (`waxcrawler`, `mudcrawler`, `sewercrawler`), floor search for `-relative center`, exact `-scene` placement, `-scene x y` on HP labels. User-validated. Steps 1–3 of the local spawner plan are done.
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Decide with the user: wrap up (PR) or add another family from the prefab index.
2. Then, separately designed: multiplayer coordination of debug spawns (see ENEMY_SYNC.md, "Future work").

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Choose between wrapping up the local spawner and adding the next enemy family.
