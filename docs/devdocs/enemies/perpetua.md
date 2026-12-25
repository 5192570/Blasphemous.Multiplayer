# Perpetva (boss, `Perpetua`)

**Status:** synced, **untested in game**. Own fight in `D03Z01S06` (flag `BROTHERS_EVENTPERPETVA_COMPLETED`), and helper in the Esdras fight. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Her own fight starts at a trigger in the room, without a `BossFightManager`. The flag is set whether she is beaten or kills the player.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- She has her own target and random numbers (channel 1), since she can fight beside Esdras.
- Her dash hurts the player it noticed, not the one it was aimed at.

## Known limits
- Each player starts the fight on their own screen by walking to the trigger.
