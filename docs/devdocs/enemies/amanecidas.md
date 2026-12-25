# Amanecidas and Laudes (boss, `Amanecidas`)

**Status:** synced, **untested in game**. Amanecidas: arenas `D21Z01S01` to `S04`; Laudes: `D08Z03S03`, flag `SANTOS_LAUDES_DEFEATED`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- One class for all five fights. The room's flags choose the weapon. No behaviour tree: she launches the next attack from her own code.
- She floats, dodges, and renews a shield with its own life.
- A tomb belongs to one Amanecida (axe `D03Z01S03`, bow `D02Z02S14`, falcata `D04Z01S04`, lance `D09Z01S01`), but the arena is picked by how many are already dead.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Identity `BOSS|Amanecidas:<weapon or Laudes>`.
- Shield damage, parry, dodge and part of the fight are reactions. A counter and Laudes's move to the next arena cut the running attack short.
- The host's prompt at the tomb gives everyone the same weapon flags and teleports them ([../architecture/DEATH.md](../architecture/DEATH.md#portals)).
- Each player's own script hands out the reward; the same reward from a teammate waits until this player has left the arena.

## Known limits
- The laser leads each screen's own player when they jump or dash.
