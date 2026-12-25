# Testing

Only **open** items live here. When an item passes, tick it, and at the next tidy move the result to the enemy or topic page (History) and delete it here. IDs (B19, B25.3...) stay stable so reports can cite them.

## Setup

- **Build:** the branch head (`claude/exciting-babbage-t7cn3q`). Rebuild the server after a protocol bump ([architecture/PROTOCOL.md](architecture/PROTOCOL.md)).
- **Players:** host = Astroprof (enters rooms first, so scene authority), guest = Cracky (follower). The two players need different names.
- **One PC, two copies** (current setup, since the move to Linux; the old Windows main PC plus VM pair is retired):
  - Nobara 44, RTX 3060, main screen 2560x1080 with an ultrawide mod. The native Linux game (`Blasphemous.x86_64`, not Proton) at `/mnt/garage/Games/Steam Library Linux/steamapps/common/Blasphemous` (path with spaces, NTFS drive).
  - Mods load through BepInEx 5.4.23.4 for Linux, started by `start_blas1_modded.sh`. Never ship loader files with the mod: Windows BepInEx files (`winhttp.dll`) do not work there and overwrite the Linux loader.
  - Player 1 runs from Steam. Player 2 runs without Steam from its own folder (own saves, settings and mod files) and copies the mods from player 1's install at each start.
  - Both copies and the server run on the same PC over `127.0.0.1`, default port 27051. The server's duplicate-IP check should pass, since SimpleTCP identifies a client by IP and port together (not yet seen in a session).
  - Each copy is started so it sees only its own controller (set up outside the mod; passed with simulated controllers, not yet with the real ones).
  - Mod config (`BepInEx/config`, section `General`): `RunInBackground = true` (default) keeps the unfocused copy running; `AcceptInputInBackground = true` (default false) keeps its controller working (item T2). Both copies need it.
  - **One command for all of it:** [`tools/coop-test/coop-test.sh`](../../tools/coop-test/coop-test.sh) pulls, builds, copies the mod into player 1, then starts the server, player 1 (window top left) and player 2 (bottom right) in that order, with `AcceptInputInBackground` and `AutoConnect` on in both. The server stops by itself once both games are closed and nobody else is connected; its output is kept in `publish/server.log` (`--no-pull`, `--no-launch`). It stops before copying anything if a step fails, a game is running or the port is taken.
  - **Controllers:** the game's Rewired is too old for the 8BitDo Pro 2 (`2dc8:3106`) and shows numbered prompts. [`tools/coop-test/pad360.py`](../../tools/coop-test/pad360.py) stands in for `pad.sh` (player 1: Steam launch option; player 2: `start-player2.sh`) and presents either pad as an Xbox 360 one. Validated with both pads (user, 25 December); player 2's is `0283:0001` since its USB fix and is found by serial number in any mode. `coop-test.sh` waits until both pads are on.
  - Building on Linux: [README.md](README.md#building).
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

- [ ] T2 **Controller in the unfocused copy** (`AcceptInputInBackground = true` in both copies): the copy without focus moves and attacks with its own controller. Its log shows `acceptInputInBackground applied: ignoreInputWhenAppNotInFocus=False` once, then `background input: focus=False, keyboard=False, mouse=False` on focus loss. Keys typed in another window (a text editor) do not reach it; on focus return its keyboard works again (`focus=True, keyboard=True`). Repeat once by switching to the other window while this copy is still loading: the same `focus=False` line appears once Rewired is ready. If the controller still does nothing, send the `linuxInputSource=` value from that line.
- [x] T3 **First session on the one-PC setup:** both copies connect to the local server with different names; spawn an enemy; both see it. **Passed (user, 25 December, `spawn acolyte`).**
- [ ] T1 `dbg execution heavy` / `any` offline on an executable enemy: a killing heavy hit (`heavy`) or any hit (`any`) opens its execution. Implemented, never tested ([architecture/DEBUG_TOOLS.md](architecture/DEBUG_TOOLS.md)).

## Open: first boss (Warden of the Silent Sorrow)

Back up both saves first, so the fight can be repeated. Both players rest at the shrine before the arena, then walk in together, host first. Details: [enemies/elderbrother.md](enemies/elderbrother.md).

- [ ] W.1 Intro plays on both screens and the fight starts on both.
- [ ] W.2 Jump slam: same landing spot on both screens; it can jump at the guest; it hurts only the player it hits.
- [ ] W.3 Ground smash: same side and timing on both screens; each player can be hit and can jump it.
- [ ] W.4 Hits from either player lower the same HP bar.
- [ ] W.5 Killed by the host, then (from the backup) by the guest: it dies once on both screens, the life bar and music end, and the room opens.

## Open: second boss (Ten Piedad)

Its doors are shut by default: with both games closed, set `openClosedBosses` to true in both copies' `Multiplayer.cfg`. Back up both saves first. Details: [enemies/pietymonster.md](enemies/pietymonster.md).

- [ ] P.1 The intro plays on both screens and the fight starts on both.
- [ ] P.2 It walks and turns the same on both screens, and goes after whoever is nearer (it can take 3 s to change its mind).
- [ ] P.3 Stomp and claw: same side and timing; each hurts only the player it hits. With player 1 far away it still attacks player 2 at its feet.
- [ ] P.4 Ground smash after losing life: once per threshold on both screens, roots in the same places.
- [ ] P.5 Spit (stay far after two stomps): thorns land in the same places. A thorn or bush broken on one screen disappears on the other.
- [ ] P.6 Hits from either player lower the same HP bar; it dies once on both screens and the room opens.
- [ ] P.7 Player 1 leaves the game mid-fight: player 2's copy keeps fighting.

## Open: the bosses after Ten Piedad

Shut by default like Ten Piedad: `openClosedBosses` true in both copies. Back up both saves. For every boss, check this list first; how it works is in [architecture/BOSS_REPLAY.md](architecture/BOSS_REPLAY.md), and each boss has a page in [enemies/](enemies/README.md).

- [ ] N.0 For each boss: intro on both screens; same attacks at the same time, aimed at the same player; each player is hurt only by what hits them on their own screen; hits from both count; it dies once on both and the room opens.
- [ ] N.1 Tres Angustias: the tower scrolls together; nobody's floor jumps.
- [ ] N.2 Charred Visage: a fireball knocked back by either player hurts her.
- [ ] N.3 Perpetva alone: the prompt shows at both doors; the wall opens for both afterwards.
- [ ] N.4 Esdras: a parry by the guest staggers him on both screens; Perpetva arrives on both.
- [ ] N.5 Melquiades: arms break on both screens and the body falls on both.
- [ ] N.6 Exposito: same side of the room; a grab holds only the player it caught.
- [ ] N.7 Quirce: the jump-then-attack moves happen once, not twice.
- [ ] N.8 Crisanta: parry and guard hit by the guest; with the True Heart on the host only, both get the second fight.
- [ ] N.9 Escribar: he vanishes on every third hit on both screens; his death takes both players to the Last Son.
- [ ] N.10 Last Son: the sword breaks on both; platforms move together.
- [ ] N.11 An Amanecida: the prompt shows at the tomb and touching it does nothing; both arrive, with the same weapon; one win gives **one** reward to each.
- [ ] N.12 Amanecida shield, dodge and parry by the guest show on the host's screen.
- [ ] N.13 Laudes: weapons change together, the arena moves together.
- [ ] N.14 Isidora: attacks fit the music on both screens.
- [ ] N.15 Sierpes: the same head on both screens while the players are far apart.
- [ ] N.16 Confessor arena (not shut): the prompt shows at the portal with `RB41` on; both arrive, waves come on both; one win upgrades the nail **once**.
- [ ] N.17 Confessor arena with one player down at the last kill: they get up and are taken back within about 20 s.

## Open: two-player items (input on both sides at once)

These waited for a second person. With the one-PC setup and T2 passing, you can run them alone (one controller per copy). Items that need three players (two guests in one parry) still wait.

- B19 Legionary, B20 vicious dasher, B21 new flagellant, B22 old flagellant, B23 shield maiden, B24 acolyte:
  - [ ] **Host parries while the guest hits** during the stagger (B19 and B20 also lack this).
  - [ ] **Host hits it while the guest's parry holds it** (`4e84c47`): on the guest's screen it leaves the parry pose at once and plays hurt (shield maiden: it stays staggered); the guest's log shows `own parry ended by the authority's hit`.
  - [ ] **Guest parries, then leaves the room** before it recovers: on the host's screen it recovers within about half a second; host log `parry mirror ended: the parriers left the room`.
- B11 Menina, B7 boomerang thrower: hand-over (the host leaves mid-fight) needs an **authored** enemy; a debug enemy does not outlive its spawner leaving.

## Open: bell ghost and the closed boss door ([enemies/bellghost.md](enemies/bellghost.md))

Try `spawn bellghost` anywhere first; the authored ones are in Mercy Dreams.

- [ ] G.1 It fades in, floats and fades out the same on both screens.
- [ ] G.2 It goes after whoever is nearer, and its shot flies on both screens and hurts only the player it hits.
- [ ] G.3 Hits from either player count; it dies once on both screens.
- [ ] G.4 The host leaves the room: the other player's copy takes over and keeps moving.
- [ ] G.5 Ten Piedad's doors (from Mercy Dreams and from the other side) stay shut and show the message (with `openClosedBosses` false).

## Open: co-op death ([architecture/DEATH.md](architecture/DEATH.md))

Protocol 23: rebuild the server. `dbg immortal off` first. The console command `kill` is a quick way to die.

- [ ] D.1 One player dies with the other alive: the body stays down on both screens, no death screen, enemies go for the other player.
- [ ] D.2 Revive: hold Interact by the body for 5 s; it gets up with half HP. Letting go holds the bar, then drains it.
- [ ] D.3 Both down: both get the death screen and respawn at their own shrine.
- [ ] D.4 Give up (hold Interact 5 s): respawns at the shrine, the other world untouched, flasks not refilled, Tears come back from the guilt fragment.
- [ ] D.5 Give up again with no charge: waits on a black screen; a Prie Dieu rest by the other player releases it.
- [ ] D.6 Spikes or a pit: self-resurrects without being downed.
- [ ] D.9 Warden door: with the other player a room behind, the prompt says to wait. With both there, only the host (P-ONE) can hold Interact, and both arrive and see the intro. Send the `[BossRoom]` log line, above all if no prompt shows.
- [ ] D.10 Reconnect the guest during the fight: it is brought into the room, alive, with the fight still in step. If this fails or misbehaves, say so: the agreed fallback is to refuse new connections while a boss fight runs.
- [ ] D.7 Warden: no give-up; a downed player gets up when the boss dies; both down is a game over.
- [ ] D.8 The teammate quits to the menu while you are down: you get the death screen.

## Watch (report when it happens)

- **Sensor range** (`2caedfd`): a puppet is tested with the Penitent's own collider boxes. If an enemy reacts to the guest *earlier* than to the host, or from too far, say which (send the host's `[Footprint]` lines).
- **New flagellant flipped last attack frame** on the guest's screen when a player dodges past (B21): not seen on later builds.
- **Shield maiden prefers the guest** (B23): possibly chance.
- **A parry that ends without a riposte** (rare): the enemy recovers on both screens at about the same time (dasher ~10 s, new flagellant ~2 s, old flagellant ~1 s, shield maiden ~0.6 s, acolyte ~1 s) and the host log shows `parry mirror ended: Cracky recovered`.

## What to send back

For each failure: which item, who was nearest, the `dbg enemies` line if the enemy stalls, and both players' BepInEx logs (the `[EnemySyncDiag]`, `[EnemyAttackSync]`, `[EnemyDamageSync]`, `[CombatStateSync]` and `[EnemyTargetDiag]` lines matter most). A screenshot helps for positions and facing.
