# Handoff

One page: where work stands and what comes next. Replace it each session; never append. Facts live in the topic pages linked here.

## Where we are (25 December)

- **Test build:** `claude/project-thread-7lu98t` at `7ea1ced`. The launch script pulls that branch, so leave it alone while the user plays.
- **Next test build:** `claude/project-thread-pfu07a`, which is `7ea1ced` plus every boss after Ten Piedad (`feir41`), the fix for frozen enemies after one game rejoins (`xz8du8`) and these docs. It builds and every patch resolves against the game, but this combination has **not been run**. **Protocol 24**, while the test build is 23: rebuild the server and both clients ([architecture/PROTOCOL.md](architecture/PROTOCOL.md)).
- **Tested in game (user, 24 and 25 December):** the Warden from entry to the open room, the core of co-op death (downed, revive, give up, game over), the bell ghost, cherub cages, a spawned acolyte, `AutoConnect` and both controllers, plus the 27 older entries of the [enemy table](enemies/README.md).
- **Fixed since but not retested:** the shared boss intro, menus that no longer pause, the bell ghost's shot, the text and get-up animation of co-op death, the Mudcrawler after a host change.
- **Untested:** Ten Piedad and every later boss (their entrances stay shut in co-op until a live test, user's decision), the other enemies synced on 25 December, co-op executions (off by default), B25 and the two-player items ([TESTING.md](TESTING.md)).
- **Known gap in the test build:** if one game restarts or reconnects alone, some enemies freeze between the two. Restart both games and the server. The next build has a fix, **untested** (RJ.1 to RJ.4).
- **Setup:** one Linux PC running both copies and the server, started by `tools/coop-test/coop-test.sh` ([TESTING.md](TESTING.md#setup)). A LAN session with a friend uses the steps in the [player README](../README.md#playing).

## Next steps, in order

1. Take the user's results from the current test build and fix what they show.
2. Move the test branch to the next build, then open the shut bosses one at a time (P and N items in [TESTING.md](TESTING.md)), starting with Ten Piedad.
3. Executions for the WheelCarrier onto the shared cores ([architecture/PARRY_AND_EXECUTION.md](architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)).
4. Co-op rules still to build ([plans/COOP_RULES.md](plans/COOP_RULES.md)) and skill hits S1 and S2 ([plans/SKILL_HITS.md](plans/SKILL_HITS.md)).

Open issues, deferred work and the user's ideas: [BACKLOG.md](BACKLOG.md). Working rules: [RULES.md](RULES.md).
