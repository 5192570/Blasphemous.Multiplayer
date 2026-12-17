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
| B13 Jar thrower (`jarthrower`) | `23aab5f`, `67f09e1` | Wander, drink-heal, chase hops, jump-and-throw, jars and death all sync; it sees and hurts the guest alone. The apex hang was the special-state cap (removed in protocol 20). |
| B15 Drowned corpse (`drownedcorpse`) | `1efea4d`, `67f09e1` | Rising, run, sinking, the guest's hits and its run hurting the guest all sync. Known, deferred to the enemy smoothness work: a 100–300 ms start lag on the guest's screen (the usual snapshot delay while it accelerates from rest); it ends together with the host's copy. |
| B16 Bell carrier (`bellcarrier`) | `1c701eb` | Syncs; detects the guest; the front is guarded. Seen: while charging it keeps going toward a far host in line ahead even with the guest right behind it. Vanilla-equivalent: the charge continues while **any** Penitent-tagged player is the first thing in its 15-unit ray ahead, and it only turns once it stops. Left as is (user). **Retest later:** the wall crash, in a spot with walls on both sides (crash animation, push-back and turn on both screens). |

## Open

### B17. Roller (`roller`) — `a634b0d`, `PENDING`

New handler. It rolls away when a player comes close, then stops, turns and shoots a straight projectile. Its idle body hurts on contact; rolling, it has no hitbox (vanilla).

First test: spawn, rolling, contact damage, no hitbox while rolling and the projectile hurting the guest all worked. Two issues, now fixed (retest):

- [ ] **Shared projectile destruction.** A shot that hits a player, a wall, or is struck down on one screen disappears on the other screen too. Expected leftover: a shot that just flies off and expires does so on each screen on its own.
- [ ] **Guest noticed at the same range as the host.** It now rolls away from (and turns to) the guest at the same distance it does for the host. This changes every enemy that uses sensors (see the note below B18).

- [ ] Rolling away, stopping and turning match on both screens, at the same place and facing.
- [ ] It reacts to the **guest** alone (host far away): rolls away from them, then shoots at them.
- [ ] Each shot fires on both screens; the projectile hurts the guest on the guest's screen and the host on the host's. A player's own screen decides whether they were hit (the other player's projectile copy passes through their puppet; expected).
- [ ] Hits blink on both screens; HP labels agree. It cannot be hurt while rolling (vanilla), on either screen.
- [ ] Death plays once on both screens, either player killing it. Execution is off online (expected).

### B18. Axe roller (`axeroller`) — `da2a2e3`

New handler. It rolls at you when close (the roll hurts), stops, then throws a curved axe. Vanilla aims every axe at the local player; online the host's copy throws at the player it targets, and the guest's copy at the nearest player it faces.

- [ ] Rolling, stopping, turning and the throw animation match on both screens, at the same place and facing.
- [ ] It reacts to the **guest** alone (host far away): rolls at them and throws at them. On the host's screen the axe flies at the guest's puppet, not at the host.
- [ ] Its roll hurts the guest on the guest's screen (and the host on the host's).
- [ ] Each axe hurts the guest on the guest's screen. The other player's axe copy passes through your puppet (expected).
- [ ] An axe that hits a player on one screen disappears on the other screen too (`PENDING`).
- [ ] It notices the guest at the same range as the host.
- [ ] Hits: blink, the hurt animation and the small push-back show on both screens, for either player's hit, with no jitter on the guest's screen.
- [ ] Death plays once on both screens, either player killing it. Execution is off online (expected).

**Note: sensor range change (`PENDING`).** Remote players used to be tested against an enemy's sensors as three points on their body, while the real Penitent trips a sensor with the edge of its collider box, so enemies noticed the guest later. A puppet is now tested with the local Penitent's own boxes. This touches every sensor-driven enemy (WaxCrawler, Bishop, Firethrower, bell carrier, rollers and others): if one now reacts to the guest *earlier* than to the host, or from too far, say which. The host's log gets one `[Footprint]` line per sensor kind (collider names, layers, sizes, offsets); please send those lines.

## What to send back

For each ❌: which step, who was nearest, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]`, `[EnemyDamageSync]` and `[CombatStateSync]` lines matter most).
