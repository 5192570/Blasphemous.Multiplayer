# Isidora, Voice of the Dead (boss, `Isidora`)

**Status:** synced, **untested in game**. Arena `D01BZ08S01`, flag `D01BZ08S01_BOSSDEAD`. Its entrance stays shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

## Vanilla
- Attacks follow the bars of the music. No behaviour tree.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Every client keeps its own music, so attacks always fit what that player hears.

## Known limits
- A follower can be up to one bar behind the host.
- The number of flames collected for the charged attack is counted on each copy.
