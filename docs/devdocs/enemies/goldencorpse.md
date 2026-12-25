# Golden corpse (`GoldenCorpse`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `GoldenCorpse` |
| Handler | `GoldenCorpseEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Cannot die: a hit sends it to sleep for 8 to 16 seconds. A room script (`GoldenCorpseAwakener`) may wake random corpses.

## Sync design

- **Authority:** vanilla.
- **Followers:** no tree, sleep timer or random waking. SpecialState: awake, napping. A follower's hit is sent with the prop event op 2.

## Open

- In-game test: [../TESTING.md](../TESTING.md) GC.1 to GC.2.
