# Tres Angustias (boss, `TresAngustiasMaster`)

**Status:** synced, **untested in game**. Arena `D03BZ01S01`, flag `D03Z04S01_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- A master owns the life and the attacks; three sisters dance along a path and act for it, or merge into one body.
- The tower scrolls upward during the fight.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Each attack carries how far the dance has gone and how high the tower has scrolled. A copy that is off scrolls a little faster or slower until it matches.

## Known limits
- A hit by another player on a single sister does not flash that sister.
