# Player death online

**Status:** implemented, untested in game. Code: `Blasphemous.Multiplayer.Client/Coop/`, `Server.cs` (co-op death section). Agreed rules: [../plans/DEATH_SYNC.md](../plans/DEATH_SYNC.md).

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

## Known limits

- A boss that is not synced only dies on the killer's screen, so it does not get a downed teammate up.
- Enemies that read the local Penitent directly may still swing at a downed body (no damage).
- A self-resurrecting scene authority still has the vanilla death reactions on its enemy copies until it respawns.
- Quitting to the menu while downed loads the last save, with no death cost.
