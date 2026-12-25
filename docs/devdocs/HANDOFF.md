# Handoff

One page: where work stands and what comes next. Replace it each session; never append. Facts live in the topic pages linked here.

## Where we are (25 December)

- **Build under test:** `claude/project-thread-7lu98t` at `cacfdd2`. Warden, Ten Piedad (doors shut), co-op death, the remaining regular enemies and co-op executions (off by default). **Protocol 23** ([architecture/PROTOCOL.md](architecture/PROTOCOL.md)). The launch script pulls that branch, so leave it as it is while the user tests.
- **Later bosses:** `claude/project-thread-feir41`, not in that build. It split off before the last regular enemies and executions, so the two branches still need a merge.
- **Gap in the build under test:** only Ten Piedad's doors are shut (`Coop/BossRooms.cs`). The later bosses are open and not synced there; `feir41` shuts them. User's decision (25 December): untested bosses stay shut until a live test.
- **Tested in game (user):** 27 entries of the [enemy table](enemies/README.md); first one-PC session, both controllers and a spawned acolyte; `AutoConnect` and the window placement.
- **Untested:** everything synced without a game on 24 and 25 December (both bosses, co-op death, executions, the newer enemies). Also T2 (input while unfocused), B25 and the two-player items.
- **Setup:** one Linux PC running both copies and the server, started by `tools/coop-test/coop-test.sh` ([TESTING.md](TESTING.md#setup)). A LAN session with a friend uses the steps in the [player README](../README.md#playing).

## Next steps, in order

1. Wait for the user's test results and fix what they show. Open items: [TESTING.md](TESTING.md).
2. Merge `feir41` with the build under test, then test its bosses one at a time.
3. Executions for the WheelCarrier onto the shared cores ([architecture/PARRY_AND_EXECUTION.md](architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)).
4. Co-op rules still to build ([plans/COOP_RULES.md](plans/COOP_RULES.md)) and skill hits S1 and S2 ([plans/SKILL_HITS.md](plans/SKILL_HITS.md)).

Open issues and deferred work: [BACKLOG.md](BACKLOG.md). Working rules: [RULES.md](RULES.md).
