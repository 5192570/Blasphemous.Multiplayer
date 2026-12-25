# Melquiades, the Exhumed Archbishop (boss, `BejeweledSaintHead`)

**Status:** synced, **untested in game**. Arena `D04Z02S22`, flag `D04Z04S01_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- The head is the enemy; arms carry the body, and breaking enough of them drops it.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Hits on an arm are repeated on every copy, and the host says when the body falls.
- The shuffled order of the light beams uses the seed of the attack.
- The body's place is sent with every attack.

## Known limits
- While the body is down on one copy, attacks wait there for up to 20 s.
