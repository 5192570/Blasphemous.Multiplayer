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
| C1 Breakables, Prie Dieu restore | `a0739ff` | Breaks sync; a rest restores them on both screens. |

## Open

### B5. Bishop (`bishop`) — `06ebeed`

- [ ] Wakes when it hears or sees the **guest** alone (host far away).
- [ ] Chase animation and position match; turns use the TURN clip without double turns or stuck poses.
- [ ] Each attack plays once on the guest's screen (one packet per attack) and the spear hurts the guest there.
- [ ] Hits play the hurt animation and blink on both screens; knock-back reaches the guest through position.
- [ ] Death clip once; killing hit just kills.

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

Design choice to confirm: **each player gets their own heads**. Heads are separate run-time enemies with no spawn identity, so they are not synced; every copy of the thrower spawns heads that chase its own player.

- [ ] Each player is chased by heads on their own screen; the other player's heads are not visible (expected).
- [ ] Heads appear every 3 s (exploding: 5 s) while you are within 16 units (exploding: 32), at most 3 per player.
- [ ] Hitting the thrower plays its hurt animation and flash on both screens and delays the next head.
- [ ] Death plays once on both screens; heads already out keep flying (vanilla).
- If you would rather share one set of heads, tell me: that needs head sync, a bigger change.

### B11. Menina (`menina`) — `0a46d20`

- [ ] Guest alone near it (host far): it wakes and steps toward its facing (it never turns, as offline). This tests the puppet perception.
- [ ] Guest in front and close: it smashes; the guest sees the smash and is hurt there, ground waves included.
- [ ] Walking and stepping back look the same on both screens, with no sliding or jitter on the guest's screen.
- [ ] The quick single steps between smashes play faster on both screens.
- [ ] Hits blink on both screens (no hurt animation, as vanilla); HP labels agree.
- [ ] Death plays once on both screens and the body disappears at the end; the killing hit just kills (no execution online).
- [ ] Hand-over (`911c10d`): host wakes it and makes it step, then leaves the room while the guest stays far. On the guest's screen it stops stepping (no endless walk, no walk off a ledge) and walks back to where it started, then reacts to the guest normally.
- Not testable with the spawner: Isabel and LionHead (same class). If you meet one in multiplayer, a quick look is welcome.

### C1. Breakables: remaining lines

- [ ] Both hit the same breakable at the same moment: it breaks once on each screen, with no error.
- [ ] A breakable that opens or triggers something when broken (if you know one): the effect happens on both screens.
- Known limit: a player in another scene does not get the break; entering later, they find it intact. Not covered: `PersistentBreakableObject`, `ImpacteableObject`.

## What to send back

For each ❌: which step, who was nearest, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]`, `[EnemyDamageSync]` and `[CombatStateSync]` lines matter most).
