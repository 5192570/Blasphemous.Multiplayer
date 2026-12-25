# Boss attack replay

How every boss after Ten Piedad is synced. **Untested in game.** No protocol change: all of it travels as `EnemyPropEvent` (protocol 23). One page per boss: [../enemies/README.md](../enemies/README.md).

## Idea

The host's copy (the scene authority) runs the vanilla fight. Each attack it launches is announced, and every other copy launches the same vanilla attack against the same player with the same random numbers. Every copy only hurts its own player. HP, hits and death use the shared enemy path ([ENEMY_SYNC.md](ENEMY_SYNC.md)).

## Parts (`ProgressSync/`)

| File | What it does |
| --- | --- |
| `BossReplay.cs` | `BossReplayHandler`, the base of every boss adapter: announce, queue, replay, reactions, death |
| `BossAutomaticReplay.cs` | the same for bosses without a behaviour tree (Amanecidas, Isidora, Sierpes) |
| `BossRandom.cs` | the same random numbers on every copy: one stream per place in the code, seeded by the attack |
| `BossCodePatch.cs` | sends the random calls and Penitent look-ups of the listed boss classes to `BossRandom` and `BossAim`; keeps followers from picking attacks; one death per copy |
| `BossSyncIdentity.cs` | `BOSS|<class>` or `BOSS|<class>:<fight>` |
| `<Boss>EnemySyncHandler.cs` | everything about one boss; the shared files name no boss except in the lists of `BossCodePatch` |

## Messages

- **Attack** (op 0): `index = sequence (11 bits) << 20 | target name hash (12) << 8 | kind (8)`; kind 255 only changes the target. The vector is the boss's `AttackData`: its position, unless its page says otherwise.
- **Reaction** (op 1): something one client saw and the others cannot, such as a parry or a hit on a guard. Shown without calling the native `Parry` on another player's copy ([../RULES.md](../RULES.md)).

## Follower

- Its own launches are refused; announced attacks wait in a queue (8) until the running one ends and the intro is over. After `ForceAfter` (5 s unless overridden; 15 s for the first) the next one starts anyway.
- An attack that answers a player (`Interrupts`) starts at once.
- `BossAim` gives the attack the announced player instead of the local one, on both sides.

## Adding a boss

1. A handler on `BossReplayHandler` (or the automatic one): `IsBusy`, `Launch`, `AttackData`, and a prefix on the launch method that asks `AllowLaunch`.
2. One row in `HandlerTypes`, and rows for its classes in `BossCodePatch`.
3. Its room in `Coop/BossRooms.cs`.

## Not synced

The boss rush (`D22Z01S01` to `S19`) and the High Wills (`D24Z01S01`).

## Logs

`[BossSync]` lines: sent and replayed attacks, forced attacks, reactions. A patch that fails writes one error and turns itself off.
