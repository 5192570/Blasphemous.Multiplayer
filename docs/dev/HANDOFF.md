# Handoff — current state and next steps

Keep this file short: replace it each session rather than appending. Detail belongs in the topic documents.

## Where we are

- **Branch:** `claude/exciting-babbage-t7cn3q`.
- **Current goal:** finish testing the synced enemies, fix the vicious dasher's guest parry, then start the agreed non-enemy plans.
- **Validated in multiplayer (user):** Fool, WheelCarrier, WaxCrawler family, stone thrower, cross crawler, Acolyte (both), Jumper (both), Walking tomb (guard included), Runner, Reek (death fix included), Nun, Shield maiden, Firethrower, Flagellant (all three prefabs; ledge fall not seen), Vicious dasher, Menina, boomerang thrower, head thrower (shared heads), Bishop, coward trapper (shared traps), jar thrower, drowned corpse, bell carrier. Decor breakables sync (breaks made while away included), Prie Dieu restore included. The Prie Dieu same-room restriction works.
- **Head sync (protocol 18):** only the host's head thrower spawns heads; guests copy them. Passed (B8), as did breakables broken while away (C2).
- **Seen once, harmless:** when a player leaves, an enemy that targeted their puppet throws one `NullReferenceException` in its vanilla `Update` before EnemySync retargets on the next frame (WheelCarrierBehaviour seen). Possible fix: retarget enemies when a puppet is removed.
- **Protocol 20:** the snapshot special-state cap (7) is gone; it dropped the jar thrower's throw-jump snapshots (apex hang, the old Jumper bug). Rebuild the server.
- **Open:** roller (B17) and axe roller (B18), both untested. Retest later: the bell carrier's wall crash (B16), where there are walls on both sides. B13–B15 passed; the drowned corpse's small run-start lag is deferred to the enemy smoothness work (ENEMY_SYNC.md open issues).
- **Vicious dasher (B9):** syncs, but the guest's parry often fails on the guest's screen (no stagger, keeps attacking), sticky per session or room. The temporary probe (`DasherParryProbe.cs`, `[DasherParryDiag]`) was removed after the fix passed. The leading theory and a prepared fix (a local recover pause on followers) are in the checklist under B9. Fix in `0a9d06f` (local recover pause on followers). With the two-way parry (`e6f7879`) the user sees no desync on either screen.
- **Plans, not implemented:**
  - [DEATH_SYNC_PLAN.md](DEATH_SYNC_PLAN.md): agreed model. D0 groundwork from the code is written (every death route ends in `Entity.KillInstanteneously`; recommendation: stop the death before `Status.Dead` for the downed state). Menu reset decided: it counts as giving up.
  - [COOP_RULES_NOTES.md](COOP_RULES_NOTES.md): boss room investigation and plan R0–R3 (lock in `Door.EnterDoor`, boss scenes from the `_BOSSDEAD` flags). User answers recorded; generic popup text for now.
  - [SKILL_HIT_SYNC_PLAN.md](SKILL_HIT_SYNC_PLAN.md): S1 and S2 only. Code reading now lists the attacker of every skill hit; S1 needs a spawn registry besides the weapon-owner check (several prayers have no owner link).
  - [PARRY_EXECUTION_SYNC_PLAN.md](PARRY_EXECUTION_SYNC_PLAN.md): parry, then execution.
- **New open issues from code reading** (in [ENEMY_SYNC.md](ENEMY_SYNC.md)): six validated enemies keep a mirrored walk/run after a hand-over until their AI wakes (one-line fix proposed, needs a go-ahead); penitence PE02 would broadcast a world reset on every room entry; when the authority's player dies, some enemies stop for the living teammate during the dead screen. All untested.
- **Tooling:** a scratch compile harness (cloud session only) builds every commit against the real game DLLs and flags direct access to originally non-public game members (Mono can throw `MethodAccessException`/`FieldAccessException` at JIT time even though the publicized GameLibs compile). Use reflection for those, as the codebase already does.

## Next steps, in order

1. The open checklist tests: B17 roller, B18 axe roller. The user reports any other desync as it shows up.
2. **Parry and execution, in the user's order (decided):** first get every enemy synced. Then a **parry-to-riposte experiment on each enemy that can be riposted**, to see how each one reacts. Only then refactor the parry sync (generic mirror code). Steps 0 and 1 are done: the generic report path, and two-way parry on the vicious dasher. The WheelCarrier is unchanged.
3. Answer the questions in the death plan (section 7) and the co-op notes (item 2). Then the two log-only probes, D0 and R0, which can share one opt-in probe build.
4. Remaining families: the Legionary (riposte-only damage; best with the parry work).

## Suggested opening for the next session

> Continue from `docs/dev/HANDOFF.md`. Here are the dasher logs / checklist results.
