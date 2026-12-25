# Crisanta of the Wrapped Agony (boss, `Crisanta`)

**Status:** synced, **untested in game**. Arena `D06Z01S25`, flag `D06Z01S25_BOSSDEAD`. Two fights in one room. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Combos run as a queue of attacks. She guards, and answers a hit on the guard with a counter.
- The second fight only happens with the True Heart in the sword.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Identities `BOSS|Crisanta` and `BOSS|Crisanta:Second`.
- Parry, air parry and guard hit are reactions. The host's copy answers a guard hit with the counter, which cuts the running attack short.
- **True Heart:** the sword of the player whose copy runs the fight decides for everyone.

## Known limits
- The counter goes to her current target, not always to the player who hit the guard.
- The walk before her killing blow moves each player on their own screen.
