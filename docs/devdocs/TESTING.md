# Testing

Only **open** items live here. When an item passes, tick it, and at the next tidy move the result to the enemy or topic page (History) and delete it here. IDs (B19, B25.3...) stay stable so reports can cite them.

## Setup

- **Build:** the branch head (`claude/exciting-babbage-t7cn3q`). Rebuild the server after a protocol bump ([architecture/PROTOCOL.md](architecture/PROTOCOL.md)).
- **Players:** host = Astroprof (main PC; enters rooms first, so scene authority), guest = Cracky (a low-power VM, follower).
- **Tools:** `spawn <target>` (one shared enemy for both), `spawn clear`, `dbg immortal on` (hits land, damage zeroed), `dbg enemies` (state dump for the enemy you are next to). See [architecture/DEBUG_TOOLS.md](architecture/DEBUG_TOOLS.md).

## How to test one enemy (same steps for all)

1. **Offline first, 30 seconds:** spawn it alone; it behaves as before (handlers attach offline too).
2. **Spawn online:** both screens show it at the same spot, facing the same way.
3. **Host nearby, guest watching:** movement, turns and attacks match on the guest's screen.
4. **Guest nearby, host far:** it goes after the **guest** and its attacks hurt the guest. The case most likely to fail.
5. **Hits:** host hits it, the guest sees the reaction; then the other way. HP labels agree.
6. **Death:** kill it once as each player. The death plays once on both screens; no revive, no invisible hitbox left.
7. **Logs:** no exceptions, no `Attack not replayed by handler` warning.

For parryable enemies add: guest parries (staggers on both screens, riposte damage agrees, recovers together), host parries (guest's hits land during the stagger), and the host log's one `[CombatStateSync] <Enemy> host mirrors parry` plus one `parry mirror ended` line per guest parry.

## Open: one-person sessions (host and guest on one desk)

### B25. Co-op reach rule (`acolyte`, `flagellantb`, `newflagellant`): `e12efd3`, `10226cf`, `86dcc76`, `2375b16`, `75352ad`

A ground enemy that sees a player it cannot walk to (ledge, gap, more than 4 units up or down) goes for a player it can reach within 10 units. Setup: the enemy on a step, one player below the ledge in front of it, the other on its own step (behind it is the best case). Design: [architecture/ENEMY_SYNC.md](architecture/ENEMY_SYNC.md#targeting-authority).

- [x] B25.1 Acolyte turns away from the player below and chases the one on its step, on both screens. **Passed (user, `75352ad`).**
- [ ] B25.2 It turns **before** its next attack: no wind-up toward the ledge followed by a flip. An attack already started finishes first.
- [ ] B25.3 Old flagellant and new flagellant: same setup, same result.
- [ ] B25.4 The player below climbs up: it can go for either again (nearest wins).
- [ ] B25.5 Both players below the ledge: it idles at the edge, as in vanilla.
- [ ] B25.6 Flat ground regression: chase, attacks, both parries as before.
- If it stalls: `dbg enemies` on the host (each player shows `reach=`); the host log shows `[EnemyTargetDiag] ... cannot reach <player>, turns to <player>` when it turns.

### B24. Acolyte parry core leftovers: `8413bd0`

- [ ] B24.4 Logs: the host's log shows `[CombatStateSync] Acolyte host mirrors parry (presentation only), owner=Cracky` and one `parry mirror ended` line per guest parry.
- [ ] B24.5 `acolyteb`: one guest parry (same code, its own animator). Note: its attack is Heavy, so most of its attacks cannot be parried (guard slide); parry a light one if it has one, else report that none could be parried.

### B21. New flagellant parry core leftovers: `a1ff0e4`

- [ ] B21.2 Guest parries and ripostes without killing: it plays hurt and then stays passive until about 2 s after the parry, on both screens.
- [ ] B21.3 Host parries: it staggers on both screens; the guest's hits land during the stagger.
- [ ] B21.6 FastAttack (the quick whip, one attack in three) plays on both screens.

### B22. Old flagellant leftovers: `9ec2855`, `1195457`

- [ ] B22.3 Guest leaves the room while it chases or attacks the guest: the host's copy keeps working (turns to the host or idles); the host log has no `NullReferenceException` or `Graph Error: 'Infinite Loop'` (it may show `saved target was destroyed (player left), reset to local`).
- [ ] B22.E Both players on the exact same spot (low priority, when convenient): it no longer idles with the host as target (`1195457`: no puppet blocks its line of sight; before, the guest's hurtbox blocked the line to the host).

### Crawlers: `c2334d6`

- [ ] MC.2 The host's own approach still wakes a pool as before (regression). If one stays asleep or faces away: `dbg enemies` on the host and send the crawler's line.

### B16. Bell carrier: `1c701eb`

- [ ] B16.R Wall crash where there are walls on both sides: crash animation, push-back and turn on both screens.

### B7. Boomerang thrower: `b5efc13`

- [ ] B7.R `rangedboomerangb` killed by a heavy hit online: it just dies (no execution).

### Tools

- [ ] T1 `dbg execution heavy` / `any` offline on an executable enemy: a killing heavy hit (`heavy`) or any hit (`any`) opens its execution. Implemented, never tested ([architecture/DEBUG_TOOLS.md](architecture/DEBUG_TOOLS.md)).

## Open: two-person sessions (someone on each screen at once)

Fold into the next session where a second person can play.

- B19 Legionary, B20 vicious dasher, B21 new flagellant, B22 old flagellant, B23 shield maiden, B24 acolyte:
  - [ ] **Host parries while the guest hits** during the stagger (B19 and B20 also lack this).
  - [ ] **Host hits it while the guest's parry holds it** (`4e84c47`): on the guest's screen it leaves the parry pose at once and plays hurt (shield maiden: it stays staggered); the guest's log shows `own parry ended by the authority's hit`.
  - [ ] **Guest parries, then leaves the room** before it recovers: on the host's screen it recovers within about half a second; host log `parry mirror ended: the parriers left the room`.
- B11 Menina, B7 boomerang thrower: hand-over (the host leaves mid-fight) needs an **authored** enemy; a debug enemy does not outlive its spawner leaving.

## Watch (report when it happens)

- **Sensor range** (`2caedfd`): a puppet is tested with the Penitent's own collider boxes. If an enemy reacts to the guest *earlier* than to the host, or from too far, say which (send the host's `[Footprint]` lines).
- **New flagellant flipped last attack frame** on the guest's screen when a player dodges past (B21): not seen on later builds.
- **Shield maiden prefers the guest** (B23): possibly chance.
- **A parry that ends without a riposte** (rare): the enemy recovers on both screens at about the same time (dasher ~10 s, new flagellant ~2 s, old flagellant ~1 s, shield maiden ~0.6 s, acolyte ~1 s) and the host log shows `parry mirror ended: Cracky recovered`.

## What to send back

For each failure: which item, who was nearest, the `dbg enemies` line if the enemy stalls, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]`, `[EnemyDamageSync]`, `[CombatStateSync]` and `[EnemyTargetDiag]` lines matter most). A screenshot helps for positions and facing.
