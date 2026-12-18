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
| B9 Vicious dasher | `4247f47`, `0a9d06f`, `e6f7879`; ported `fb505d5` (retest B20) | **Two-way parry** (parry plan step 1). The cause of the old guest-parry bug was not proven: most likely the mirrored attack loop resumed after the riposte (ENEMY_SYNC.md). Known gap: a guest hit during the host's lunge (lag) still counts. |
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
| B17 Roller (`roller`) | `a634b0d`, `2caedfd` | Rolling away, stopping, turning, reacting to the guest alone, contact damage, no hitbox while rolling, hits and death all sync. Shots now share their destruction (hit, wall, struck down) and the guest is noticed at the host's range (Penitent footprint). Known, deferred to the smoothness work: a throw sometimes starts later on one screen, so one copy flies a little earlier. |
| B18 Axe roller (`axeroller`) | `da2a2e3`, `2caedfd` | All items passed, shared axe destruction and equal notice range included. |

## Open

**Note: sensor range change (`2caedfd`, passed for the rollers).** Remote players used to be tested against an enemy's sensors as three points on their body, while the real Penitent trips a sensor with the edge of its collider box, so enemies noticed the guest later. A puppet is now tested with the local Penitent's own boxes. This touches every sensor-driven enemy (WaxCrawler, Bishop, Firethrower, bell carrier, rollers and others): if one now reacts to the guest *earlier* than to the host, or from too far, say which. The host's log gets one `[Footprint]` line per sensor kind (collider names, layers, sizes, offsets); please send those lines.


### B19. Legionary (`legionary`) — `16a5534`, `4c4b706`, `8fcff86`, `4e84c47`, `2508098`, `73704a9`

New handler, with a two-way parry built like the vicious dasher's. Vanilla: it walks, chases, then picks a light attack or a spin; its shield blocks normal hits, so it only takes damage in short windows of its attacks and after a parry (the riposte). The third hit while hurt makes it taunt and call lightning on its target. Only the light attack can be parried; a guarded spin (heavy hit, guard slide) cuts its lunge short (vanilla `OnAttackGuarded`: a 1-unit drift forward over 1 s).

- [x] Walking, chasing, both attacks and their lunges match on both screens, at the same place and facing. Two light attacks in a row replay twice. (User: syncs fine; it also wanders when it sees no player.)
- [x] It reacts to the **guest** alone (host far away): chases and attacks them. Its attacks hurt the guest on the guest's screen.
- [x] **Guest parries** the light attack: the guest's copy staggers; on the host's screen it staggers too and stops attacking. The guest's riposte damages it (HP labels agree), it plays hurt on both screens, and it resumes. If the guest does not riposte, it recovers after about 0.75 s on both screens. (Passed over three runs, ~30 parries; the recovery without a riposte was not watched on purpose.)
- [ ] **Host parries**: same, seen from the guest's screen. While it is staggered by the host's parry, the guest's hits land too. (Host parry and riposte work; the guest hitting during the host's stagger is not confirmed yet.)
- [x] Hurt: the third hit while hurt makes it taunt on both screens; the lightning strikes the player it targets (on that player's screen). (Seen striking Cracky.)
- [x] Death plays once on both screens, either player killing it. (Guest's lethal riposte: passed twice, `parry mirror ended: enemy died`. Host's killing blow: passed, death and animation synced.)
- [x] Logs: the host's log shows `[CombatStateSync] Legionary host mirrors parry` and `parry mirror ended: Cracky recovered` (or `: riposte`) around a guest's parry. Each guest parry shows **one** `mirrors parry` line and one `ended` line.
- [ ] **Host hits it while the guest's parry holds it** (`4e84c47`): on the guest's screen it leaves the parry pose at once and plays hurt with the host. The guest's log shows `own parry ended by the authority's hit`.
- [ ] **Guest parries, then leaves the room before it recovers** (`4e84c47`): on the host's screen it recovers within about half a second. The host's log shows `parry mirror ended: the parriers left the room`.
- **Deferred: needs a second person** (both players' inputs at once). The host-parry item's guest hits, the host hitting during the guest's parry and the guest leaving mid-parry stay open until someone can play the other screen. Fold them into the next two-person session (B9 dasher retest on the core covers the same code).
- Note (`8fcff86`): the parry now runs through the shared parry core (`EnemyParrySync`), step 1 of the refactor. Expected: no visible change from the items above. With a third player, two guests parrying the same stagger would keep it on the host until both recover (not testable with two players).

- [x] **Guest guards the spin** (`2508098`, fixed in `73704a9`; protocol 21: rebuild the server): the **Legionary** (not only the guest, whose guard slide is vanilla) ends its spin short on both screens, a moment later on the guest's (one round trip). The guest's log shows `[EnemyGuardSync] Legionary: local guard of its spin sent`; the host's shows `[EnemyGuardSync] Legionary spin cut short: Cracky guarded it` (before `73704a9`'s follow-up: `pushed back: Cracky guarded its spin`), or `guard dropped, spin already over here`: report that. Passed: 11 guards sent, 11 applied, none dropped; the user saw the spin stop short instead of travelling 2–3 units further.

Known, separate (death plan D0): vanilla stops its AI when the **local** player dies, so the host dying freezes it for everyone.

### B20. Vicious dasher on the parry core (`viciousdasher`) — `fb505d5`

Regression of B9 after the port to the shared parry core. Expected: nothing looks different.

- [x] Dash wind-up, lunge and attack loop still match on both screens; its hits hurt the guest on the guest's screen.
- [x] **Guest parries**: it staggers on both screens. The riposte damages it (HP labels agree); on the guest's screen it pauses about a second and then follows the host again (no instant attack loop: the old B9 bug).
- [ ] **Host parries**: it staggers on both screens; the guest's hits land during the stagger. (Deferred: two-person.)
- [x] Death plays once on both screens, either player killing it.
- [x] Logs: the host's log shows `[CombatStateSync] ViciousDasher host mirrors parry (presentation only), owner=Cracky` and one `parry mirror ended` line per guest parry (`riposte` or `Cracky recovered`).
- **B20 result (user):** passed except the two-person items; the host's log shows one mirror and one `riposte` end per guest parry, HP agreeing (70 → 40 → 10), then death.
- Two-person items (when someone can play the other screen): host hits it while the guest's parry holds it (on the guest's screen it leaves the stagger at once; the guest's log shows `own parry ended by the authority's hit`); guest parries and leaves the room (the host's copy recovers within half a second).

### B21. Flagellant on the parry core (`flagellant`, `newflagellant`) — `a1ff0e4`

The parry was one-way (the parrier's screen only); now the host's copy follows a guest's parry too.

- [x] Patrol, chase and both attacks still match on both screens (regression). **Open (user):** the last frame of an attack sometimes shows flipped when a player dodges past it, on the guest's screen only (the host's is fine). The Legionary and the dasher do not show it (user). **Not seen again on later builds (user)**, although no change targeted the new flagellant (only `ApplyParriedHit` returning true); treat as intermittent and watch for it. Likely cause, unconfirmed: the guest's replayed attack runs about a snapshot behind, so the host's turn toward the dodging player arrives while the guest's clip is still on its last frame.
- [ ] **Guest parries** (partly seen: the host mirrored Cracky's parry and a lethal riposte ended it with `enemy died`; the 2 s pause after a non-lethal riposte is still to watch): it staggers on **both** screens and stops attacking on the host's (new). The riposte damages it (HP labels agree) and it plays hurt; it then stays passive until about 2 s after the parry, on both screens, before attacking again.
- [ ] **Host parries**: it staggers on both screens; the guest's hits land during the stagger.
- [x] Death plays once on both screens, either player killing it.
- [x] Logs: the host's log shows `[CombatStateSync] NewFlagellant host mirrors parry (presentation only), owner=Cracky` and one `parry mirror ended` line per guest parry (`riposte` or `Cracky recovered`).
- Two-person items (later): host hits it while the guest's parry holds it; guest parries and leaves the room.

### B22. Flagellant B on the parry core (`flagellantb`) — `b928dbe`

The host's copy now follows a guest's parry too (it was one-way). Same build as B20 and B21.

- [x] Wander, chase, attacks, falls and hurt still match on both screens (regression). **Passed (user):** wander, self-lash, chase, attacks, hurts both players; the spawn drop (+3 above the floor) plays falling and landing on both screens. It never walks off a ledge by itself (its tree turns or stops there).
- [x] **Both players near it, one on each side, about half a screen apart** (`5bc26a4`) **Passed on `511b74b` (user): it switches between players and attacks both; host log shows the line-of-sight fix applying.** Edge case (user): both players on the exact same spot, it idled with the host as target, because the guest's hurtbox blocked the line to the host. Fix `1195457` (untested): no puppet blocks sight. Low priority; check when convenient.: it picks one player and chases and attacks them, instead of standing still between you (seen on the host before). If it stalls again, send the host's log: `[EnemyTargetDiag] Flagellant sensor target ... -> ...` lines show its target switching. **Still stalls (user, after `5bc26a4`):** both players together on one side, it stands idle; the diag showed only a few switches, so the cause is something else. Evidence (host log, user): while it stood idle the saved target was Cracky and the committed one was local; when Cracky left and the saved target reset to local, it attacked within a second. Fix `ed0a240` (untested): the commitment follows the player the sensors picked. Retest with both players together near it; if it still stalls, type `dbg enemies` in the host's console (`d8ab48b`) and send the `[EnemyDebugDump]` line: tree, saved target, committed target, distances, animator state, sensor contents. The same rule applies to the acolyte and the bell carrier, which use the same sensors. **Still stalls (user, after `ed0a240`):** dump showed saved=Cracky, target=Cracky, 3.9 units away, Idle for 5 s, Cracky in its vision sensor. Cause: the tree's chase step checks line of sight on the Enemy layer, and the puppet's PvP hurtbox is on that layer, so a puppet was never in sight. Fix `49ceabe`, which broke the tree on spawn (FieldAccessException: a private field read directly), fixed in `511b74b` (untested): the check ignores the puppet's own colliders. Retest with both players near it; the host log shows `[EnemyTargetDiag] ... line of sight to _Cracky: only the puppet's own hurtbox was in the way, allowed` when the fix applies.
- [ ] **Guest leaves while it chases or attacks the guest** (`9ec2855`): the host's copy keeps working (turns to the host's player or idles), and the host's log has no `NullReferenceException` / `Graph Error: 'Infinite Loop'` lines; it may show `[EnemyTargetDiag] Flagellant sensor ...: saved target was destroyed (player left), reset to local`. Before: the host's tree broke with those errors every frame.
- [x] **Passed (user, `1195457` build).** **Roll through it and stay close** (`f2dcc04`): it keeps swinging at you on its other side, and the guest's screen shows every swing (the host's log has one `[EnemyAttackSync] Sending Flagellant attack` per swing). Before: the guest's copy stopped attacking for 3–6 s, then ran in place.
- [x] **Passed (user).** **Guest parries**: it staggers on **both** screens and stops moving and attacking on the host's (new). The guest's own stagger is no longer cut short by the host's copy moving. The riposte damages it (HP labels agree) and it plays hurt on both screens, then resumes. Its HP never jumps to half on either screen.
- [x] **Passed (user).** **Host parries**: it staggers on both screens; the guest's hits land during the stagger.
- [x] **Passed (user).** Death plays once on both screens, either player killing it.
- [x] (Seen in the `511b74b` log: two guest parries, one ended by riposte, one by the killing riposte.) Logs: the host's log shows `[CombatStateSync] Flagellant host mirrors parry (presentation only), owner=Cracky` and one `parry mirror ended` line per guest parry (`riposte` or `Cracky recovered`).
- Moveset: one attack state (`Attack`, one clip, looping while ATTACK holds: repeated whips are separate loops, each relayed since `f2dcc04`). No second attack in its animator or code. The fast double attack belongs to the new flagellant (EN01): each attack is `FastAttack` with a 33% chance, else `Attack`.
- Two-person items (later): host hits it while the guest's parry holds it; guest parries and leaves the room.

### New flagellant overlap stall (user): vanilla ledge guard, not fixing

With the guest standing inside it (d=0.37), the new flagellant stood still on the host's screen. Dump (host, user): `state=NewFlagellantIdleState, target=local, d=0.28, canSee=True, canReach=False`, standing at a step edge. Vanilla: Idle and Patrol only start a chase when `CanSeeTarget() && CanReachPlayer()`; `CanReachPosition` samples the floor 1 unit below each point on the way to the target, and fails at a ledge. So it is the vanilla ledge guard, with the local Penitent as target: no multiplayer code involved, and normal play rarely gets there (contact damage pushes the player off; `dbg immortal` lets you stand in it). Not fixing (user triage: rare, cosmetic, ends when anyone moves). `dbg enemies` now describes it (`32b5b2c`): state, target, attack cooldown, memory, sight, reach, clip. If it happens again, send the host's line.

- [ ] Watch for FastAttack (quick whip) on both screens.

### B23. Shield maiden on the parry core (`shieldmaiden`) — `3f85819`

The host's copy now follows a guest's parry too (it was one-way). Same build as B20–B22. This build also changes the core for every ported enemy: a hit ends a mirrored stagger only if that enemy's own hit does (B19–B22 behave as before).

- [x] **Passed (user).** Walk, chase, attacks and the front guard still match on both screens (regression).
- [x] **Passed (user).** **Guest parries**: it staggers on **both** screens and does not attack on the host's (new). A riposte damages it (HP labels agree) and it flashes, but it stays staggered until its timer ends (vanilla). It recovers about 0.6 s after the parry on both screens.
- [x] **Passed (user).** **Host parries**: it staggers on both screens; the guest's hits land during the stagger.
- [x] **Passed (user).** Death plays once on both screens, either player killing it.
- [x] **Passed (user).** Logs: the host's log shows `[CombatStateSync] ShieldMaiden host mirrors parry (presentation only), owner=Cracky` and one `parry mirror ended: Cracky recovered` line per guest parry (never `riposte` for this enemy).
- Two-person items (later): host hits it while the guest's parry holds it (it stays staggered on both screens); guest parries and leaves the room.
- Watch (user): it seemed to prefer the guest over the host; possibly chance. Targeting is the shared nearest-player rule (1.25 s commitment); report if it keeps happening.

Note for B20–B23: the riposte follows a parry automatically; only rarely does a parry end without one. When that happens, check that the enemy recovers on both screens at about the same time (dasher ~10 s, new flagellant ~2 s, old flagellant ~1 s, shield maiden ~0.6 s), and that the host's log shows `parry mirror ended: Cracky recovered`. Seen once on the new flagellant (B21; the parrying player was hit in the same moment, which cancels the riposte in vanilla too): both screens recovered together (user).

Also in this build: the game's `[TRACE][INPUT] The input blocker PLAYER_LOGIC ...` lines no longer appear in the log (`VanillaInputTraceFilterPatch`); other traces stay.

### B24. Acolyte on the parry core (`acolyte`, `acolyteb`) — `8413bd0`

The host's copy now follows a guest's parry (it was one-way), and a host parry now shows on the guest's screen. Vanilla: the acolyte staggers about 1 s (sped-up ParryReaction), then recovers to idle; a riposte ends the stagger.

- [x] **Passed (user, `acolyte`).** Wander, chase, attacks, hurt and death still match on both screens (regression).
- [x] **Passed (user, `acolyte`).** **Guest parries**: it staggers on **both** screens and stops moving and attacking on the host's. The riposte damages it (HP labels agree). Without a riposte it recovers after about 1 s on both screens, and its HP does not jump to half.
- [x] **Passed (user, `acolyte`).** **Host parries**: it staggers on both screens; the guest's hits land during the stagger.
- [ ] Logs: the host's log shows `[CombatStateSync] Acolyte host mirrors parry (presentation only), owner=Cracky` and one `parry mirror ended` line per guest parry.
- Not a bug (user report, host screen): acolyte on an upper step at the ledge, guest on the lower step in front of it, host behind it on the same step: it faces the guest and idles. Its tree chases only when `IsGrounded` (floor ahead) holds, else Idle, so a target below a ledge is unreachable (vanilla, as alone); the host behind it is outside its vision and hearing sensors, so it does not notice them (vanilla too). Moving closer puts the host in a sensor and it chases. Not fixing.
- [ ] `acolyteb`: one guest parry (same code, its own animator).
- Not a bug (user, `75352ad`; vanilla, not fixing): `acolyteb` stood in the air above the step edge between the players (screenshot). Seen on both screens, so it is the host's copy, not the follower replay. Likely vanilla: the mod never touches its physics controller or gravity, and AcolyteVariant_B is tuned to walk off ledges (its floor-ahead probe reaches 2 units down, against 0.4 for the plain acolyte), so it steps past the edge, where its controller apparently still stands on the corner. Check (user): with the host disconnected, the guest's copy became the authority, running the vanilla tree and physics alone, and it kept walking on air at the same edge (same enemy, not a fresh spawn). Classed as vanilla.
- Two-person items (later): host hits it while the guest's parry holds it; guest parries and leaves the room.

### B25. Co-op reach rule (`flagellantb`, `acolyte`, `newflagellant`) — `e12efd3`, `10226cf`, `86dcc76`, `2375b16`, `75352ad`

First test (`e12efd3`, user): still stalled, `dbg enemies` showed `reach=False` for both players, the host on its own step included. Cause: the acolyte's pivot sits about 1.7 above its feet, so the floor samples started too high. `10226cf` measures from the floor under the enemy.

Second test (user): reach was right (host on its step `reach=True`, guest below `reach=False`), but it still faced the guest and idled: the host stood behind it, outside its sensors and its forward sight ray, and it only turned on a target switch. `86dcc76` also turns it toward the reachable target when its sensors see only the unreachable player.

Third test (`2375b16`, user): unchanged, host 2.5 behind it on its step (`reach=True`), guest below (`reach=False`). Likely cause: the host was its target and inside its hearing sensor, a branch that never turned. `75352ad` turns it there too when an unreachable player is in its sensors. If it still stalls, send the `dbg enemies` acolyte line: it now also shows tree, target, treeTarget, facing, onSight, onRange, floorAhead and who each sensor holds.

New co-op rule (not vanilla): a ground enemy that sees a player it cannot walk to (across a ledge, a gap, or more than 4 units above or below) goes for a player it can reach within 10 units instead of idling at the edge. With nobody reachable, it keeps the nearest (vanilla). Setup: the enemy on a step, one player below the ledge in front of it, the other on its own step (behind it is the best test).

- [x] **Passed (user, `75352ad`).** Acolyte (the B24 stall): it turns away from the player below and chases the one on its step, on both screens.
- [ ] It turns **before** its next attack: no wind-up toward the ledge (the player below) followed by a flip (user report; `2375b16` drops the target commitment to an unreachable player at once). An attack already started finishes first.
- [ ] Old flagellant and new flagellant: same setup, same result.
- [ ] The player below climbs up to its step: it can now go for either (nearest wins again).
- [ ] Both players below the ledge: it idles at the edge as in vanilla (nobody reachable).
- [ ] Regression on flat ground: chase, attacks and both parries as before.
- If it still stalls: `dbg enemies` on the host and send the enemy's line; each player now shows `reach=True/False`. The host's log shows `[EnemyTargetDiag] ... cannot reach <player>, turns to <player>` when it switches.

### Mud crawler pool (`c2334d6`)

- [x] Guest reaches a two-crawler pool first, host stays away: in the middle, both crawlers turn toward the guest, rise and crawl to them, on both screens. **Passed (user).**
- [ ] The host's own approach still wakes them as before (regression).
- If one stays asleep or faces away: `dbg enemies` on the host, and send the crawler's line (it shows facing, targets and each sensor's box with who is inside).

## What to send back

For each ❌: which step, who was nearest, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]`, `[EnemyDamageSync]` and `[CombatStateSync]` lines matter most).
