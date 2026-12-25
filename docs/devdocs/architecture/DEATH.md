# Player death online

**Status:** implemented. Downed, revive, give up, game over and the Warden's room passed in game (user, 25 December); open items D and W in [../TESTING.md](../TESTING.md). Code: `Blasphemous.Multiplayer.Client/Coop/`, `Server.cs` (co-op death section). Agreed rules: [../plans/DEATH_SYNC.md](../plans/DEATH_SYNC.md).

## How it works

- **Downed:** a prefix on `Entity.KillInstanteneously` stops a death that leaves a body, so `Status.Dead` is never set and no vanilla death listener runs. Life is held at 1, input is blocked (`COOP_DOWNED`), the damage area is off and hits are refused. The body plays `Death` and its animator stops.
- **Only with company:** the rules apply while another connected player is in a level. Alone, and in Boss Rush, Miriam and Demake, death is vanilla.
- **Server decides:** each client reports `Absent` / `Alive` / `Downed` / `Stuck`. The server declares the game over (everyone down, including after a disconnect or quit to menu) and accepts or refuses a revive, so simultaneous events have one order.
- **Game over:** the held `KillInstanteneously` runs, so the whole vanilla chain happens.
- **Revive:** hold Interact within 1.8 units. Progress is counted on the reviver's client, holds when interrupted, then drains.
- **Self-resurrection** (give up, pit, spikes, menu reset): vanilla death; `Penitent.Respawn` skips `EnemySpawner.Reset` and keeps the flask count; the guilt drop takes the Tears. With no charge left the respawn is held until a Prie Dieu rest or a game over.
- **Enemies:** `CoopDeathManager.IsTargetable` removes downed players from target choice and sensor tests.
- **Logs:** `[CoopDeath]` lines give the route and every transition. They stand in for the D0 probe; remove the per-death ones once validated.

## Choices made while implementing (change if wrong)

- Give up: hold Interact for 5 s (release it first; user). No extra key binding. Never in a boss fight (user).
- Boss arenas: besides the global rule, everyone **in the arena** being down is a game over for them, even with a teammate alive elsewhere. Without it they could be locked in with no give-up.
- A menu reset in a boss fight downs the player instead of giving up.
- Revive hold 3 s, then drains 20% of the bar per second. All values are in `deathSettings`.
- Charges are not saved: reconnecting restores them.

## Boss rooms (user)

Nobody may be anywhere but the boss room while its fight runs. Code: `Coop/BossRooms.cs`, the "Boss room entry" region of `CoopDeathManager.cs`.

- A door into a live boss room never opens by itself while a teammate is in the game. At it, a prompt shows: the **host** (the player connected longest who is in the game; the server says who) holds Interact once every player is alive and in that room (or already inside), and everyone goes through that door (`LifeOp.BossEntry`, checked by the server).
- A player who joins or reconnects while the fight runs is pulled in.
- While a fight runs, doors out of the room refuse.
- A pit or spikes in a boss room downs the player at their last standing position instead of self-resurrecting them.
- A room whose boss is dead is an ordinary room.
- The scene table lists the levels of the game data that hold a `BossFightManager`. Several death flags are not named after their arena (Ten Piedad: scene `D01Z04S18`, flag `D01Z06S01_BOSSDEAD`). Seen in game for the Warden only; the log line `[BossRoom] fight started in <scene>, known=...` shows the real one.
- A boss whose sync is missing or untested keeps its entrance shut, with a message (`BossRooms.Closed`; now every boss except the Warden). The client setting `openClosedBosses` (default false) opens them for testing. Confessor arenas are not shut: they hold ordinary enemies.
- The Last Son has no door: Escribar's script takes each player there.
- Perpetva has no `BossFightManager`: her fight runs from her appearance to the flag `BROTHERS_EVENTPERPETVA_COMPLETED`.

### Portals

**Implemented, untested.** Code: `Coop/BossPortals.cs`. The Amanecidas' tombs and the Confessor portals teleport the one player who touches them. In co-op touching does nothing; the same host prompt shows there, and the entry message carries the teleport (and the Amanecida's weapon) in its door field, so no protocol change.

- Confessor portals keep their vanilla condition: the bead `RB41` must be equipped, by the host. Without it the portal says that nothing happens.
- Rewards that depend on how many are already owned (`QI107` to `QI110`, the Confessor nails) are given by each player's own script. The same reward from a teammate waits until this player leaves the arena; otherwise one win would give two.
- A cutscene in a Confessor arena does not gather the others: everyone arrives at the same spot, and the arena never announces that its fight has begun, so it could pull players in mid-fight.
- A Confessor arena counts as a boss room until its `CONFESSOR_n_ARENACOMPLETED` flag: no give-up, latecomers are brought in, and the flag gets a downed player up. A player still inside 20 s after it is taken back to the Confessor.

## Getting up

A revive shows the sprites of the death backwards over a second (`Coop/DeathAnimationPlayer.cs`), animator off and input blocked: scrubbing the animator backwards fired its sound every frame (seen in game). A proof of concept the user asked for. The reviver sees it on the teammate's puppet; a third player sees them pop up.

A puppet of a downed player is kept lying by its life state, whatever animation arrives: seen standing in game after an enemy kill, where the hit's hurt animation cut the death off (log: "death animation ended before it could be held") and the death was never sent.

## Debug commands

`kill player` downs. `kill player prieudieu` goes straight to the shrine, spending no self-resurrection charge. `kill all` acts on the game it is typed in: its enemies die and its own player is downed (the game's own command throws on the player, so the mod handles the player separately).

## Known limits

- A boss that is not synced only dies on the killer's screen, so it does not get a downed teammate up.
- Enemies that read the local Penitent directly may still swing at a downed body (no damage).
- A self-resurrecting scene authority still has the vanilla death reactions on its enemy copies until it respawns.
- Quitting to the menu while downed loads the last save, with no death cost.
