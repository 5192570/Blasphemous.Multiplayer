# Our Lady of the Charred Visage (boss, `BurntFace`)

**Status:** synced, **untested in game**. Arena `D02Z03S20`, flag `D02Z05S01_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- A face and up to two hands move between points that each attack picks.
- After two hand attacks the third one makes the face move.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Face position, hand counter and second hand are sent with every attack, so a copy that missed one is right again at the next.
- A fireball knocked back at the face counts for the player who knocked it back.

## Known limits
- None known.
