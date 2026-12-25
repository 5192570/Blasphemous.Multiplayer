# Handoff

One page: where work stands and what comes next. Replace it each session; never append. Facts live in the topic pages linked here.

## Where we are

- **Co-op death** (branch `claude/project-thread-7nt3vl`, on top of the first boss branch): implemented with the boss room host prompt, **untested in game**, protocol 23 ([architecture/DEATH.md](architecture/DEATH.md); test items D.1 to D.10 in [TESTING.md](TESTING.md)). The notes below predate it.
- **Ten Piedad** (branch `claude/project-thread-fhk846`): synced, **untested in game**, no protocol change. Doors shut unless `openClosedBosses` is set ([enemies/pietymonster.md](enemies/pietymonster.md); test items P.1 to P.7).
- **Every boss after Ten Piedad** (branch `claude/project-thread-feir41`): synced on a shared attack replay layer, with the host's prompt at every arena, **untested in game**, no protocol change. Entrances shut unless `openClosedBosses` is set ([architecture/BOSS_REPLAY.md](architecture/BOSS_REPLAY.md); test items N.0 to N.17).
- **Branch:** `claude/project-thread-0vx1xs` (continues `claude/exciting-babbage-t7cn3q`). It also contains `claude/project-thread-7lu98t` (Warden, co-op death, bell ghost: untested in game). **Protocol 23** (rebuild the server after a pull that bumps it; [architecture/PROTOCOL.md](architecture/PROTOCOL.md)).
- **Enemies:** 27 pages in [enemies/](enemies/README.md), all synced; status per enemy in the table there.
- **Parry core** ([architecture/PARRY_AND_EXECUTION.md](architecture/PARRY_AND_EXECUTION.md)): Legionary, vicious dasher, both flagellants, shield maiden and acolyte are on it and passed their one-person tests. The two-person items wait for a second player ([TESTING.md](TESTING.md)).
- **Co-op reach rule** (acolyte, old and new flagellant; `e12efd3` … `75352ad`): the acolyte turn passed (user). Turn-before-attack, the flagellants and the edge cases are open (B25 in [TESTING.md](TESTING.md)).
- **`acolyteb` walking on air** at a step edge: vanilla (the offline check reproduced it), not fixing ([enemies/acolyte.md](enemies/acolyte.md)).
- **Test setup changed:** one Linux PC running two copies of the game and the server (details in [TESTING.md](TESTING.md#setup)). The two-player items can now be run alone once `AcceptInputInBackground` (T2) passes.
- **Since the migration** (both untested in game): a copy that loses focus while loading now switches its keyboard and mouse off (`5911d54`, T2); the published server no longer crashes when started with arguments such as `-p 27051` (`88ed522`, checked with a plain TCP connection).
- **Local build works:** .NET 8 SDK in `~/.dotnet` on the user's PC (not on `PATH`); 88ed522 built with no errors and the access check showed only the known harmless lines. Zips in `publish/88ed522/` of the user's checkout.
- **First one-PC session worked** (user, 24 December): `tools/coop-test/coop-test.sh` starts everything, both copies connect and see each other. Both controllers and a spawned acolyte work (T3 passed, 25 December). T2 (input while unfocused) is not confirmed in words yet.
- **Validated (user, 24 December):** `AutoConnect` (joins the last server when the first save loads) and the window placement in the script.
- **Docs:** rebuilt into this folder (`docs/devdocs/`); the old `docs/dev/` is deleted (in git history).

## Next steps, in order

0. The first boss fight, in its own thread (user's choice). The enemy tests below are postponed until then.
1. T2 and T3 (the new setup), then B25 and the two-player items in [TESTING.md](TESTING.md). Fix what they show.
2. **Co-op executions** are written but untested and off by default (`coopExecutions`): test items E.0 to E.9, then the WheelCarrier onto the shared cores, last ([architecture/PARRY_AND_EXECUTION.md](architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)).
3. Co-op death test items D.1 to D.10, then co-op rules R0–R3 ([plans/COOP_RULES.md](plans/COOP_RULES.md)), skill hits S1–S2 ([plans/SKILL_HITS.md](plans/SKILL_HITS.md)).
4. Test the enemies synced on 25 December without a game: the later "Open" sections in [TESTING.md](TESTING.md), in the order the areas are reached. Known gaps: [enemies/CANDIDATES.md](enemies/CANDIDATES.md).

Open issues and deferred work: [BACKLOG.md](BACKLOG.md). Working rules: [RULES.md](RULES.md).

## Suggested opening for the next session

> Continue from `docs/devdocs/HANDOFF.md` (first time in a new workspace: `MIGRATION.md`). Here are the results for B25 (and anything else tested).
