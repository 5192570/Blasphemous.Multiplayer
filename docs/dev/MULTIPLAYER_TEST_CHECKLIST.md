# Multiplayer test checklist: overnight enemy batch

Everything here is **implemented and untested**. Each line is one thing to see in game. Mark it ✅ or ❌ and note what you saw. A ❌ with the BepInEx log of both players is enough to diagnose it.

Build: the branch head (`claude/exciting-babbage-t7cn3q`). Host = Astroprof (scene authority), guest = Cracky (follower). Spawn while connected with `spawn <target>` (both players see one shared enemy), remove with `spawn clear`. `dbg immortal on` keeps you alive while watching attacks; the hit still lands, only the damage is zeroed.

## How to test one enemy (same steps for all)

1. **Offline first, 30 seconds:** spawn it alone and check it still behaves as before (handlers are attached offline too).
2. **Spawn online:** both screens show it at the same spot, facing the same way.
3. **Host nearby, guest watching:** movement, turns and attacks match on the guest's screen.
4. **Guest nearby, host far:** the enemy goes after the **guest** and its attacks hurt the guest. This is the case most likely to fail.
5. **Hits:** the host hits it and the guest sees the reaction, then the other way round. HP labels agree.
6. **Death:** kill it once as the host and once as the guest. The death plays once on both screens, with no revive and no invisible hitbox left behind.
7. **Logs:** no exceptions, and no `Attack not replayed by handler` warning.

## Priority order

1. Quick retests of older work (section A): they confirm the shared code still works.
2. New enemies in section B, in order. Earlier ones share more with validated enemies.

## A. Retests

| # | What | Commit | Look for |
| --- | --- | --- | --- |
| A1 ✅ | Walking tomb guard | `5952464` | The guest's hits on its **back** (the tomb side) are blocked (guard effect, no HP loss) exactly like the host's; hits on its front damage it. The prefab guards its back; old docs said "front" (fixed in `6fbc2ea`). |
| A2 ✅ | WheelCarrier one attack | (generic attack replay) | One WheelCarrier attack still replays on the guest. |
| A3 ✅ | Runner and Reek after the reflection fix | `482aae0`; Runner spawn error fixed after the offline smoke test | Runner: no `NullReferenceException` in `RunnerBehaviour.OnUpdate` right after `spawn runner`; scream/turn-around still works (the handler now sets a private property by reflection). Reek: off-camera vanish still skipped online. No `MethodAccessException`/`FieldAccessException` in logs. |
| A4 | WheelCarrier parry and riposte execution after parry step 0 | step 0 of PARRY_EXECUTION_SYNC_PLAN.md (generic combat-state report) | Must behave exactly as before. Use the authored WheelCarrier in D01Z01S01 (host enters first). (1) **Guest** parries it: the host sees the stagger, and it recovers on both screens when the guest's copy recovers. (2) Guest parries and ripostes into the execution: the host sees the executable stun, then the finisher, then one death. (3) Host does the same once: the guest sees it. In the guest's log: `[CombatStateSync] Reported local state enemy=WheelCarrier`. In the host's log: `[CombatStateSync] Host mirrors follower state ... enemy=WheelCarrier`. The old tag was `[WheelCarrierStateSync]`; only the name changed. |

**Results (user, online):** A1 the walking tomb syncs and guards normally for the guest. A2 an authored WheelCarrier syncs as before; the known one-frame blink on the executing player's screen after an execution remains (open issue in ENEMY_SYNC.md, deferred). A3 the Runner syncs with no console error; the Reek syncs and does not despawn when both players walk away from it.

## B. New enemies

### B1. Runner (`runner`) — `82d9409` ✅

- [x] Sees the guest and runs at them; the guest sees it run (`RUN`) and gets hit on contact (heavy). ✅ (user: it sees the guest outside the host's range and charges; both players take contact damage)
- [x] Target behind it: turn-around clip plays on both screens, sometimes followed by a scream. ✅ (user)
- [x] Scream below half life (frenzy) shows on the guest's screen. ✅ (user: the red frenzy effect shows on both screens)
- [x] Killing hit just kills (no execution prompt online). ✅ (user: no prompt seen)
- Known loss: the host's copy never screams when it runs over the guest.

### B2. Reek (`reek`) — `f89dd38`, death fix `7c56ff4` ✅

- [x] Walks toward the nearest player (guest included); turn clip on both screens. ✅ (user)
- [x] Contact damage hurts the guest on the guest's screen. ✅ (user)
- [x] Death = charge then explosion on both screens; the blast hurts whoever stands in it on their own screen. ✅ on retest (user: both players nearby, one kill each, explosion on both screens, the blast hurts both, no leftover). Reproduced later when the **guest** landed the killing hit with the host some distance away: the guest's copy stood dead. Fixed (see ENEMY_SYNC.md); retest ✅ (user: one kill by each player with the other at a distance or around a corner, no desync).
- [x] Walk it off the host's camera: it must **not** vanish online. ✅ (user: no despawn when both players walk away)

### B3. Nun (`nun`) — `4f87de2` ✅

- [x] Walks and turns (turn clip) the same on both screens.
- [x] Guest nearest: it chases the **guest** (it used to keep chasing its first target).
- [x] Attacks replay on the guest's screen and hurt the guest there.
- [x] After an attack it keeps facing its target and does not flip toward the host for a moment.
- [x] Hits blink; death clip once; killing hit just kills.

### B4. Shield maiden (`shieldmaiden`) — `6562f3f` ✅

- [x] While its shield is up, front hits are guarded for **both** players; hits from behind damage it. The shield drops while it attacks (animator-driven, as in vanilla).
- [x] Attacks replay and hurt the guest on the guest's screen.
- [x] Host parries it: the guest sees the stagger. Guest parries their copy: the stagger shows on the guest's screen (local only, expected) and it recovers by itself.
- [x] Near other enemies, the guest's copy does not jitter (push-apart skipped on followers).
- [x] Guest nearest: it chases the guest. Flash on hits; death once; killing hit just kills.

### B5. Bishop (`bishop`) — `06ebeed`

- [ ] Wakes when it hears or sees the **guest** alone (host far away).
- [ ] Chase animation and position match; turns use the TURN clip without double turns or stuck poses.
- [ ] Each attack plays once on the guest's screen (one packet per attack) and the spear hurts the guest there.
- [ ] Hits play the hurt animation and blink on both screens; knock-back reaches the guest through position.
- [ ] Death clip once; killing hit just kills.

### B6. Firethrower (`firethrower`) — `1cdb4cc` ✅

- [x] Sees the guest: it stops, plays its wind-up (the `CHARGE` clip: it does not run, it gathers before spewing), then fires, on both screens at the same time. ✅ (user: it stops for about a second with a subtle wind-up, then fires)
- [x] The fire burns the guest on the guest's screen; standing in it keeps burning. ✅ (user)
- [x] Turn clip on both screens; the fire comes out of the facing side after a turn. ✅ (user; vanilla never fires mid-turn)
- [x] Death of the **firethrower**: fire stops at once, no burning area left on either screen. ✅ (user)
- [x] No `Firethrower: WANDER` / `Firethrower: IDLE` lines in the host's log (vanilla logged one per frame; removed in `c842a5d`). ✅ (user, on `04ea7de`)
- First test (user): syncs and detects the remote player.

### B7. Boomerang thrower (`rangedboomerang`, `rangedboomerangb`) — `b5efc13`

- [ ] `rangedboomerang` wanders; `rangedboomerangb` stands still (its prefab never patrols).
- [ ] Guest within about 12 units and in sight: it stops, faces the guest and throws on both screens.
- [ ] On the guest's screen the boomerang flies at the guest (nearest player on the side it faces), comes back, and the thrower catches it and recovers.
- [ ] The guest is hurt by the boomerang on the guest's screen (`dbg immortal` shows the hit).
- [ ] After recovering it keeps facing its target (no flip toward the host).
- [ ] Repeated throws keep matching (the copy waits for its own boomerang before the next throw).
- [ ] `rangedboomerangb` is executable offline; online the killing hit just kills.
- [ ] Hand-over (`911c10d`): host makes it walk, then leaves the room while the guest stays out of its range. On the guest's screen it stops walking (no walk-in-place) and throws again once the guest comes in range.

### B8. Head thrower (`headthrower`, `headthrowerexploding`) — `7d5f57e`

Design choice to confirm: **each player gets their own heads**. Heads are separate enemies spawned at run time (no spawn identity), so they are not synced. Every copy of the thrower spawns heads that chase its own player.

- [ ] Each player is chased by heads on their own screen; the other player's heads are not visible (expected).
- [ ] Heads appear every 3 s (exploding: 5 s) while you are within 16 units (exploding: 32), at most 3 per player.
- [ ] Hitting the thrower plays its hurt animation and flash on both screens and delays the next head.
- [ ] Death plays once on both screens; heads already out keep flying (vanilla).
- If you would rather share one set of heads, tell me: that needs head sync, a bigger change.

### B9. Vicious dasher (`viciousdasher`) — `4247f47`

- [ ] Sees the guest and dashes at them: the guest sees the wind-up, then a fast slide with the ghost trail, ending in front of the guest.
- [ ] Its attack loop plays on the guest's screen and hurts the guest there.
- [ ] During the lunge neither player can hit it (vanilla invulnerability); after it lands, both can.
- [ ] Host parries it: the guest sees the stagger. Vanilla quirk: if nobody ripostes, the recovery sets its life to half of base (50), so after a host parry the HP label may jump on both screens; that is expected.
- [ ] Guest parries their copy: the stagger shows on the guest's screen (before parry step 1 on the guest's screen only; see "Two-way parry" below), it recovers by itself after about a second, and its HP label does **not** jump (on the guest's copy the recovery's life change is undone; the host's life stays the truth).
- [ ] Flash on hits from either player; death plays once; killing hit just kills (no execution online).
- Known gap: a guest hit that lands during the host's lunge (lag) still counts.

**Results (user, online, `04ea7de`):** syncs. One finding: when the remote player parries, the dasher does not stagger (the user was unsure whether at the parry or the riposte). If this is the host's screen for a guest parry, it is the current design (a guest's parry is not reported to the host; see PARRY_EXECUTION_SYNC_PLAN.md, steps 1–2). If the guest's own screen shows no stagger either, it is a bug: to confirm.

**Follow-up (user):** inconsistent, but it only ever happens on the guest's game (no stagger after a parry, the dasher keeps attacking), never on the host's. Temporary probe added: `ProgressSync/DasherParryProbe.cs`, log tag `[DasherParryDiag]` (parry check result and facing inputs, `Parry()`, stagger state entry, who clears `IS_PARRIED`, recovery). To capture: the guest parries the dasher until it fails at least once, then send the guest's log (the host's helps too).

**More detail (user):** once it fails, every later guest parry fails too; when it works, every later one works. The penitent's riposte always follows a parry automatically (a well-timed press would open the execution window, which is off online). The probe now also logs authority changes (`SetAuthority(...)`, `2aae539`).

**Leading theory (code reading, not yet confirmed by logs):**
1. *Sticky* = which player is the **scene authority**. The server makes the first player to enter a scene its authority, and it stays so until they leave. So in some rooms Cracky's copy is the authority, in others a follower, and the result holds for the whole room.
2. When the guest's copy is a **follower**, the parry does stagger it, but only until the automatic riposte lands. Vanilla `ViciousDasher.Damage` clears `IS_PARRIED` on any hit and starts a 1 s recover pause (`ResetParryRecover`, then the state machine idles in `ViciousDasherDeathState`). On a follower the state machine is off, so the pause never happens. The `ATTACK` bool mirrored from the authority (still attacking on its side) takes the copy straight back into its attack loop. It looks like "no stagger, keeps attacking".
3. When the guest's copy is the **authority**, the whole vanilla chain runs (stagger, riposte, 1 s pause), and the host sees it through the mirrored parry state.

**Expected in the log if this is right:**
- The failing room: the guest's `SetAuthority(False)`.
- `Parry check result=True` → `Parry() ran: role=follower` → `Stagger state entered` → within a fraction of a second, `IS_PARRIED cleared by ... ViciousDasher.Damage ...`.

**Prepared fix (not written yet):** on a follower, when a local hit ends a local parry, hold a local 1 s recover pause that copies the vanilla pause: `ATTACK` off, no dash/attack mirroring, then re-apply the authority's current state. It is presentation only, for the player who parried; the full two-way parry stays in PARRY_EXECUTION_SYNC_PLAN.md.

**What to look for with `0a9d06f`:** after the guest's riposte, the dasher on the guest's screen pauses about a second instead of attacking again at once. In the guest's log: `Local recover pause started` right after `IS_PARRIED cleared by ... ViciousDasher.Damage`. If parries still fail with **no** such line, the theory is wrong and the log shows where the chain stops.

**How to test (each test about 10 guest parries: 5 letting the automatic riposte play, 5 with a timed attack press):**
1. Guest alone with the dasher, host far away (other end of the room).
2. Dasher between the two players.
3. Both players on the same side of the dasher.

For each test, note: **who entered the room first** (that player is the room's authority until they leave), whether the guest's screen shows the stagger, whether the host's screen shows the dasher stagger or only the Penitent's parry move, and what happened just before the first failure. Then send both players' logs. To check the authority theory directly, repeat one test after swapping who enters the room first.

**Supporting evidence (code):** the two enemies whose guest parry is validated, the new flagellant and the shield maiden, both keep a local parry timer on followers (`_localParryRemaining`) that holds back mirrored attacks while the local stagger lasts. The dasher handler has no such guard, and its attack is a held `ATTACK` bool rather than one trigger per attack, so the loop resumes the moment `IS_PARRIED` clears.

**Fix in `0a9d06f`** (applied before the logs, at the user's test round, so one round checks the theory and the fix together; the probe stays in and logs `Local recover pause started/ended`). Shape, in case it must be rewritten: a prefix/postfix on `ViciousDasher.Damage(Hit)` notices, on a follower, a hit that turns a local `GotParry` off; the handler then stops `ATTACK` and the dash trigger and ignores mirrored states for 1 s (`OnSyncUpdate` ends it), except a mirrored dash or lunge, which ends it early; then it re-applies the authority's latest state. Authority changes cancel it.

**Results, first round on `0a9d06f` (user, online; host entered first, so Cracky's copy was a follower):** the guest parried 4 times and killed the dasher. The guest's log shows the whole chain each time: `Parry() ran: role=follower`, then `Stagger state entered`, then the riposte (`IS_PARRIED cleared by ... ViciousDasher.Damage`), then `Local recover pause started` and, about 1 s later, `Local recover pause ended, re-applying authority state 3`. The host never parried in this round.
- User's report: the host's screen showed **no stagger** for these guest parries. This is the current design (line "Guest parries their copy" above), not the B9 bug: a guest's parry is never reported to the host. The log agrees: the authority's copy stayed in state 3 (the attack loop) throughout, and the host saw only the riposte damage (`Host applied hit`). The fix is the two-way parry, PARRY_EXECUTION_SYNC_PLAN.md step 2.
- Still to confirm by eye: that the guest's screen showed the stagger and the 1 s pause each time.
- Minor, to fix when the probe is removed: a pause that is still running when the dasher dies ends 1 s later and tries to re-apply state 3. This is harmless, since a dead dasher ignores it, but `ApplyDeath` should cancel the pause.

**Two-way parry (parry plan step 1).** Host enters first, so the host's copy is the authority. Guest parries:
- [ ] **Riposte:** the guest lets the automatic riposte play. The **host's screen** now shows the dasher staggered (not attacking the guest's figure), then the riposte hit, then about a 1 s pause before it attacks again. The guest's screen is as before.
- [ ] **No riposte:** the guest parries, then steps back without attacking. Both screens show the stagger, and it recovers on both at about the same moment (about 1 s). Its HP label does **not** jump to 50 on either screen.
- [ ] **Host interrupts:** the guest parries and the **host** hits it during the stagger. The stagger ends on both screens and the HP drops once.
- [ ] **Owner leaves:** the guest parries, then quits to the menu during the stagger. On the host's screen it recovers within about half a second.
- [ ] The host's own parries still look as before on both screens.
- Logs: guest `[CombatStateSync] Reported local state enemy=ViciousDasher ... state=1`, then `state=0`; host `[CombatStateSync] ViciousDasher host mirrors parry by Cracky`, then `... ended: stagger ended by a hit` (riposte) or `owner recovered` (no riposte).

**Results (user, online, `e6f7879`):** "Seems fixed now. I don't see any desync." This covers the dasher parry on both screens with the two-way parry. Each line above was not reported separately. The temporary probe (`DasherParryProbe.cs` and its log lines) was removed after this result.

**Correction to the theory above:** the user always enters a room first, so the guest's copy was always the follower. Room authority cannot be what varied. What most likely varied (not proven, since no failing log was captured) is the authority copy's state at the moment of the guest's riposte. In its attack loop (`ATTACK` held), the follower copy restarted attacking. Otherwise it fell back to idle, and the parry looked fine. The fix covers both cases.

### B10. Flagellant (`flagellant`, `newflagellant`) — `fd4e384` ✅

- [x] Patrol walk and chase run look the same on the guest's screen (walk clip vs run clip).
- [x] Guest nearest, host far: it sees the guest, runs at them and attacks the guest.
- [x] Both attacks replay on the guest's screen: the heavy swing and the quicker fast attack (about one in three), once per attack, and they hurt the guest there.
- [x] The step forward during a swing shows on the guest's screen without a stutter or a jump back.
- [x] Two attacks in a row (stand in range and keep blocking): the guest sees both, not one.
- [x] Hits from either player play its hurt animation (even mid-swing) and blink on both screens; it does not flip back and forth when the guest hits it from behind.
- [x] Host parries it: the guest sees the stagger, and it recovers after about 2 s on both screens.
- [x] Guest parries their copy: the stagger shows on the guest's screen only (expected) and recovers by itself after about 2 s.
- [—] Optional, hard to arrange: if it falls off a ledge, the guest sees the fall and landing clips.
- [x] Death plays once on both screens; the killing hit just kills (no execution online).
- `flagellant` (life 50, strength 20) and `newflagellant` (life 100, strength 10) share one handler: test one fully, spawn the other once. `flagellantb` is the older class: see B12. **Results:** `newflagellant` spawned once online and works properly (user).

**Results (user, online):** patrol syncs; it recognises the remote player; the self-harm animation syncs with its flash; attacks look in sync; the parry animation works both ways (one parry by each player, watched on the other screen). Not confirmed: falling off a ledge (it stops at the cliff edge). Overall impression: syncs well, no issue seen. The user then confirmed every line above except the ledge fall, with the two windows stacked side by side (only the ~24 ms LAN delay between them).

### B11. Menina (`menina`) — `0a46d20`

- [ ] Guest alone near it (host far): it wakes and steps toward its facing (it never turns, as offline). This tests the puppet perception.
- [ ] Guest in front and close: it smashes; the guest sees the smash and is hurt there, ground waves included.
- [ ] Walking and stepping back look the same on both screens, with no sliding or jitter on the guest's screen (the walk clips do not move the follower copy).
- [ ] The quick single steps between smashes play faster on both screens.
- [ ] Hits blink on both screens (no hurt animation, as vanilla); HP labels agree.
- [ ] Death plays once on both screens and the body disappears at the end; the killing hit just kills (no execution online).
- [ ] Hand-over (`911c10d`): host wakes it and makes it step, then leaves the room while the guest stays far. On the guest's screen it stops stepping (no endless walk, no walk off a ledge) and walks back to where it started, then reacts to the guest normally.
- Not testable with the spawner: Isabel and LionHead (same class, synced in their own areas). If you meet one in multiplayer, a quick look is welcome.

### B12. Flagellant B (`flagellantb`) — `04ea7de` ✅

The older flagellant class (different AI from B10). **First and most important:**
- [x] Guest alone near it, host far away: it notices the guest, turns, runs at them and attacks them. This answers the one unknown (its line-of-sight check against the guest's puppet). If it ignores the guest, send both logs and stop here.

Then the usual:
- [x] Wander walk and chase run look the same on the guest's screen.
- [x] Its attack replays on the guest's screen, once per attack, and hurts the guest there; no stutter from the attack step.
- [x] Hits from either player play its hurt animation on both screens; it does not flip when the guest hits it from behind.
- [x] Host parries it: the guest sees the stagger. Guest parries their copy: the stagger shows on the guest's screen and ends when it moves or attacks again.
- [x] Death plays once on both screens and the body disappears; the killing hit just kills (no execution online). Try one kill by each player.
- [—] Optional: if it falls off a ledge, the guest sees the falling clips.

**Results (user, online):** works properly, including the guest-alone chase (the line-of-sight question is answered: puppets pass). In play it reads as a blue flagellant with faster, stronger attacks. Execution excluded online, as intended. Ledge fall not seen.

## C. Scene objects

### C1. Decor breakables (signs, hanged corpses, urns) — BreakableSync ✅

**Results (user, online, `3e0480f`):** breaks sync between the players. ❌ When one player rested at a Prie Dieu, the breakables did not come back on the other player's screen. Fixed afterwards: the shared reset now also restores them (retest the line below).

**The server must be rebuilt too:** this adds a new message type (27) that the server relays to players in the same scene.

- [ ] Both players in the same scene. The host breaks a breakable: it breaks on the guest's screen too (animation and sound), and the guest can no longer hit it.
- [ ] Same, with the guest breaking one.
- [ ] Both hit the same breakable at the same moment: it breaks once on each screen, with no error.
- [ ] A breakable that opens or triggers something when broken (if you know one): the effect happens on both screens.
- [ ] Logs: `[BreakableSync] Sent break of ...` on the breaker, `[BreakableSync] Applied break of ...` on the other player, and no `no such breakable exists here` warning.
- [x] After a Prie Dieu rest by one player, the broken breakables are restored on **both** screens (fix `a0739ff`, retested by the user).
- Known limit: a player in another scene does not get the break. If they enter the scene later, the object is still intact for them.
- Not covered: multi-hit persistent breakables (`PersistentBreakableObject`) and hit-only decor (`ImpacteableObject`).

## What to send back

For each ❌: which step, who was nearest, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]` and `[EnemyDamageSync]` lines matter most).
