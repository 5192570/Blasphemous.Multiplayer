# Quirce, Returned by the Flames (boss, `Quirce`)

**Status:** synced, **untested in game**. Arena `D09Z01S03`, flag `D09Z01S03_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Some attacks jump first and then launch themselves a second time.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- The second launch belongs to the running attack: neither announced nor refused.

## Known limits
- A dash that is blocked on one copy only leaves that copy off until the next attack.
