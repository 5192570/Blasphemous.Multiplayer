# Sierpes (boss, `Snake`)

**Status:** synced, **untested in game**. Arena `D20Z02S08`, flag `D20Z02S08_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Two heads; vanilla attacks with the one that is in the camera's view. No behaviour tree.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- The heads' own places, not the camera, say which one is out.
- Each attack carries the part of the fight.

## Known limits
- Climbing waits for each player's own camera; a copy gets up to 15 s before the next attack is forced.
