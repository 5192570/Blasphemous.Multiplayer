# The Last Son of the Miracle (boss, `PontiffGiant`)

**Status:** synced, **untested in game**. Arena `D07Z01S05`, entered by Escribar's script, not by a door. It is reached only through Escribar, whose door stays shut unless `openClosedBosses` is set.

## Vanilla
- He stands still; a sword with its own life attacks and comes back after it breaks.
- Platforms run on a clock.

## Co-op
- Attacks are announced by the host's copy and replayed by the others ([architecture/BOSS_REPLAY.md](../architecture/BOSS_REPLAY.md)).
- Each attack carries the place of the sword.
- Every client reports its own hits on the sword; every copy subtracts them.
- The platform clock is sent by the host.

## Known limits
- A player who reconnects during this fight is not brought in; they wait at Escribar's door.
