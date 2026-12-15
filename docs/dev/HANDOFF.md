# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q` (restarted from `main` after PR #7 merged).
- **Current goal:** sync more families, each tested in multiplayer with the debug spawner. Order agreed by difficulty: stone thrower → cross crawler → flagellant (assessment in [ENEMY_SYNC.md](ENEMY_SYNC.md#family-assessments-decompiled-code-not-tested)).
- **Last change:** stone thrower remote-player wake/throw and cross crawler adapter (execution disabled online); both untested. Earlier: player-spawn signal for debug spawns (user-validated: JarThrower, CowardTrapper).
- Enemy sync state is summarised in [ENEMY_SYNC.md](ENEMY_SYNC.md). Synced enemies: Fool, WheelCarrier, WaxCrawler (incl. MudCrawler variant).

## Next steps, in order

1. Multiplayer test: stone thrower with a guest alone nearby; cross crawler (walk, attack, hits, death, killing heavy hit just kills).
2. Rest of the tier 1 offline smoke test.
3. Flagellant adapter (largest: parry/execution, dash, falling).

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Report the stone thrower multiplayer test and tier 1 smoke-test results.
