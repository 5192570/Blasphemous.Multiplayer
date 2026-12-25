# His Holiness Escribar (boss, `PontiffOldman`)

**Status:** synced, **untested in game**. Arena `D07Z01S02`. His death leads to [the Last Son](pontiffgiant.md); the flag `D07Z01S02_BOSSDEAD` comes only after both. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Every hit interrupts him; every third one makes him vanish.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Each copy counts the same hits and runs the escape by itself.

## Known limits
- Hits that arrive at the same moment can make one copy escape slightly earlier; the next attack brings it back in step.
