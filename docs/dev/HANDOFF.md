# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q`.
- **Current goal:** sync the remaining tier 1 families, each tested in multiplayer with the debug spawner.
- **Validated in multiplayer (user):** Fool, WheelCarrier, WaxCrawler family, stone thrower, cross crawler, Acolyte (both), Jumper (both), Walking tomb (guard included), Runner, Reek (death fix included), Nun, Shield maiden, Flagellant (all three prefabs: `flagellant`, `newflagellant`, `flagellantb`; ledge fall not seen). Decor breakables sync, Prie Dieu restore included.
- **Implemented overnight, still untested:** Bishop, boomerang thrower (both), head thrower (both), vicious dasher, Menina. Firethrower is validated except the log check. Details per enemy in [ENEMY_SYNC.md](ENEMY_SYNC.md); the test plan is [MULTIPLAYER_TEST_CHECKLIST.md](MULTIPLAYER_TEST_CHECKLIST.md).
- **Tooling:** a scratch compile harness (cloud session only) built every commit against the real game DLLs and flagged direct access to originally non-public game members (Mono can throw `MethodAccessException`/`FieldAccessException` at JIT time even though the publicized GameLibs compile). Use reflection for those, as the codebase already does.

## Next steps, in order

1. Run [MULTIPLAYER_TEST_CHECKLIST.md](MULTIPLAYER_TEST_CHECKLIST.md) and report results.
2. Fix what fails, one enemy at a time.
3. Remaining families: the deferred ones (BellCarrier, JarThrower, rollers, CowardTrapper, DrownedCorpse, Legionary). `flagellantb` is done and validated.
4. Execution is disabled online for the synced executable enemies (the WheelCarrier's riposte finisher excepted), and a guest's parry shows on the guest's screen only. The plan for both is [PARRY_EXECUTION_SYNC_PLAN.md](PARRY_EXECUTION_SYNC_PLAN.md): parry first, then execution from riposte, then the heavy routes.

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Here are the checklist results.
