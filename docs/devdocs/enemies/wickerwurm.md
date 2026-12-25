# Exposito, Scion of Abjuration (boss, `WickerWurm`)

**Status:** synced, **untested in game**. Arena `D05Z02S14`, flag `D05Z01S13_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- A serpent that moves along splines and changes sides; the child grabs.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- The side of the room is sent with every attack; the head never follows snapshots.
- The grab is per player: the hand on each screen looks for that screen's player.

## Known limits
- Nobody sees a teammate being held by the child.
