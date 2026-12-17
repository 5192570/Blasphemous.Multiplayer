# Multiplayer test checklist

Each open line is one thing to see in game. Mark it ✅ or ❌ and note what you saw. A ❌ with both players' BepInEx logs is enough to diagnose it. Passed items are kept as one row each. Their full test lines and history are in git (this file before `0bb4b29`).

Build: the branch head (`claude/exciting-babbage-t7cn3q`). Host = Astroprof (enters rooms first, so scene authority), guest = Cracky (follower). Spawn while connected with `spawn <target>` (both players see one shared enemy), remove with `spawn clear`. `dbg immortal on` keeps you alive while watching attacks; the hit still lands, only the damage is zeroed.

## How to test one enemy (same steps for all)

1. **Offline first, 30 seconds:** spawn it alone and check it still behaves as before (handlers are attached offline too).
2. **Spawn online:** both screens show it at the same spot, facing the same way.
3. **Host nearby, guest watching:** movement, turns and attacks match on the guest's screen.
4. **Guest nearby, host far:** the enemy goes after the **guest** and its attacks hurt the guest. This is the case most likely to fail.
5. **Hits:** the host hits it and the guest sees the reaction, then the other way round. HP labels agree.
6. **Death:** kill it once as the host and once as the guest. The death plays once on both screens, with no revive and no invisible hitbox left behind.
7. **Logs:** no exceptions, and no `Attack not replayed by handler` warning.

## Passed (user-validated online)

| Item | Commit | Notes |
| --- | --- | --- |
| A1 Walking tomb guard | `5952464` | The guest's hits on its back (tomb side) are guarded, as for the host. |
| A2 WheelCarrier attack replay | generic | Known, deferred: a one-frame blink on the executing player's screen after an execution (ENEMY_SYNC.md). |
| A3 Runner and Reek after the reflection fix | `482aae0` | No access exceptions; the Reek does not vanish off camera online. |
| A4 WheelCarrier parry and execution after parry step 0 | `b2ace6c` | Behaves as before (user). |
| B1 Runner | `82d9409` | Known loss: the host's copy never screams when it runs over the guest. |
| B2 Reek | `f89dd38`, `7c56ff4` | Death explosion on both screens, either player killing it. |
| B3 Nun | `4f87de2` | |
| B4 Shield maiden | `6562f3f` | A guest parry is local only (no two-way parry yet). |
| B6 Firethrower | `1cdb4cc`, `c842a5d` | |
| B9 Vicious dasher | `4247f47`, `0a9d06f`, `e6f7879` | **Two-way parry** (parry plan step 1). The cause of the old guest-parry bug was not proven: most likely the mirrored attack loop resumed after the riposte (ENEMY_SYNC.md). Known gap: a guest hit during the host's lunge (lag) still counts. |
| B10 Flagellant (`flagellant`, `newflagellant`) | `fd4e384` | A guest parry is local only. Ledge fall not seen. |
| B12 Flagellant B | `04ea7de` | Ledge fall not seen. |
| B11 Menina | `0a46d20` | Guest-alone wake and attack, steps, animations and death all sync. Hand-over line not testable with the spawner: a debug enemy does not outlive its spawner leaving. Retest with an authored Menina (or Isabel or LionHead) if one is met. |
| B7 Boomerang thrower (`rangedboomerang`, `rangedboomerangb`) | `b5efc13` | Tested on `e0df906`. The wanderer wanders, the B variant stands still. Both see the guest alone, throw at them, and hurt them with the boomerang and on contact. The boomerang can be parried. No flip; repeated throws match. Not reported: the B variant's killing hit online (it should just kill, no execution). Hand-over not testable with the spawner. |
| B5 Bishop | `06ebeed` | All checks passed. Vanilla, confirmed: a player it hurts is not pushed back (its hit sets `forceGuardslide`, which skips `PenitentDamageArea.HitDisplacement`), so its next quick stab lands in the hurt invulnerability (hurt clip plus 0.5 s) and does nothing. Same offline. |
| B8 Head thrower (`headthrower`, `headthrowerexploding`) | `cf512a5`, `c871f86` | **Shared heads** (head sync, protocol 18): same heads and float paths on both screens; heads switch target mid-chase. Exploding heads explode on both screens; the blast hits and knocks back the other player (watched with `dbg immortal on`, so the damage amount itself was not seen). Both players can hurt and kill the thrower. Expected: a late joiner does not see heads spawned before it entered. |
| C2 Breakables broken while away | `34588a5` | A player entering the room later finds the breaks already applied. Needs the rebuilt server. |
| C1 Breakables | `a0739ff` | Breaks sync; a rest restores them on both screens; simultaneous hits give no error. A break that reveals something looked synced, too (not proven whether live or via the reset). |
| B14 Coward trapper (`cowardtrapper`) | `97b4d57`, `cd9c7de` | **Shared traps** (protocol 19): traps spawn, hurt, break on a hit and vanish on their own on both screens. Sees and hurts the guest alone; either player can kill it. |

## Open

### B13. Jar thrower (`jarthrower`) — `23aab5f`, retest on `FIXCOMMIT`

First test (user): everything synced except the jump-and-throw. At the apex the guest's copy hung in the air for a moment, then snapped to the ground. Same cause as the old Jumper peak hang: snapshots with a special state above 7 were dropped, and the throw-jump phases are 9–11. The cap is removed in protocol 20 (**rebuild the server**). Retest the jump-and-throw line; the rest passed.

- [x] Wanders and drinks (heal animation) the same on both screens; HP rises on both labels after a drink.
- [x] Sees and goes after the **guest** alone (host far away): runs, hops toward them.
- [ ] Hops and the jump-and-throw look the same on the guest's screen (no sliding through the air, no landing loop, **no hang at the apex**).
- [x] Each throw sends one jar on the guest's screen too; a jar hurts the guest there. The host's jar flies through the guest's puppet (expected: each screen's own jar hits its own player).
- [x] Hits flash on both screens; death plays once on both, either player killing it.

### B15. Drowned corpse (`drownedcorpse`) — `1efea4d`, retest on `FIXCOMMIT`

First test (user): wake, rising and the loop sync, and the guest's hits work. Two desyncs: (1) its run did not hurt the guest. Cause: the attack only hits while `Behaviour.IsChasing`, which the guest's copy never had; it is now carried as a SpecialState bit. (2) On the guest's screen it ran in place for about a second before catching up (both stopped together). Cause not known yet: a temporary `[CorpseDiag]` log now records state changes, the Run state and run start/stop on both sides. Send both logs from one charge at the guest. Needs protocol 20 (rebuild the server).

New handler. It cannot die (vanilla): a hit only makes it sink. Spawn it on flat ground with room to run.

- [ ] Rising, running and sinking match on both screens, at the same place and facing. **No run in place on the guest's screen before it moves.**
- [ ] It wakes for the **guest** alone (host far away) and charges at them; its run **hurts the guest** on the guest's screen.
- [ ] The host hits it: it sinks with the hurt flash on both screens.
- [ ] The guest hits it: it sinks on both screens and does not pop back up on the guest's screen for a moment.
- [ ] It rises again later (8–16 s) on both screens. The helmet may differ between screens (expected, cosmetic).

### B16. Bell carrier (`bellcarrier`) — `1c701eb`

New handler. Needs protocol 20 (its special state uses values above 7). Its front is guarded (vanilla): only hits on its back hurt it. Spawn it on flat ground with room to charge.

- [ ] Waking (bell rising), idle, start of the run, running, stopping, turning and crashing into a wall match on both screens, at the same place and facing.
- [ ] It wakes for the **guest** alone (host far away), turns to them and charges when the guest stands in front of it on the same floor.
- [ ] Its charge hurts the guest on the guest's screen, and the host on the host's screen.
- [ ] Front hits do nothing for either player. Back hits flash on both screens and make it turn to chase, for either player.
- [ ] Death plays once on both screens, either player killing it. Execution is off online (expected).

## What to send back

For each ❌: which step, who was nearest, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]`, `[EnemyDamageSync]` and `[CombatStateSync]` lines matter most).
