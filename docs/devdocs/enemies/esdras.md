# Esdras, of the Anointed Legion (boss, `Esdras`)

**Status:** synced, **untested in game**. Arena `D08Z01S01`, flag `D08Z01S01_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Walks and strikes; a parry staggers him, and hits during the recovery make him counter.
- Calls Perpetva late in the fight.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- A parry is sent as a reaction: the other copies show the stagger without the native parry.
- Every copy calls Perpetva by itself; she has [her own page](perpetua.md).

## Known limits
- A dash that is blocked on one copy only leaves that copy off until the next attack.
