# Head thrower (`HeadThrower`) and its heads (`ChasingHead`)

| | |
| --- | --- |
| Spawn targets | `headthrower` (`HeadThrower` / `EN09`), `headthrowerexploding` (`HeadThrower_Exploding` / `EN09`) |
| Handler | `HeadThrowerEnemySyncHandler.cs`, `ChasingHeadEnemySyncHandler.cs` |
| Status | Validated (user, B8), shared heads included |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

The thrower never moves or attacks: `HeadThrowerBehaviour.OnUpdate` spawns a head every `SpawningInterval` (3 s; 5 s exploding) while `Enemy.Target` is within `MinDistanceBeforeSpawn` (16; 32 exploding), up to 3 alive (its tree component is disabled in the prefab; no throw animation exists in its code). A head (`ChasingHead`; the exploding prefab swaps the attack for `ExplodingHeadAttack`) is a separate enemy that flies after its target; on contact it attacks once and plays its death clip, whose exit destroys it. The sprite's float loop picks its direction at random in `OnStart`.

## Sync design

- **Heads are shared** (protocol 18). Only the host's thrower spawns (`HeadThrowerSpawnPatch`), aimed at EnemySync's committed target. Each head gets the ID `DEBUG|HEAD|<host>|<n>` in `DebugEnemyRegistry` and is announced with `EnemyHeadSpawn` (28); guests instantiate the thrower's `HeadPrefab` under that ID, so snapshots, hits and deaths use the debug-enemy paths.
- **Heads on guests:** `Chase` blocked, snapshots followed; float direction derived from the head ID on both copies (`ChasingHeadFloatDirectionPatch`); contact counts only against the local Penitent (`ChasingHeadContactPatch`, `ExplodingHeadContactPatch`); the copy that touched reports the death (`ReportScriptedDeath`). The exploding blast is a death-clip event, so it plays on every copy and hurts each copy's own Penitent.
- **The thrower:** life, hits and death synced. A hit plays `HURT`, flashes and delays the next head on every copy (`SyncHitOnDamage`); death turns the spawner off and plays `DEATH`, whose clip exit destroys it. Heads already out keep flying, as in vanilla.

## Open

- A late joiner does not see heads spawned before it entered (expected).
- Blast damage to other enemies is local (health snapshots correct the guest).

## History

- `cf512a5`, `c871f86` (B8): same heads and float paths on both screens; heads switch target mid-chase; exploding heads explode on both screens and the blast hits and knocks back the other player (watched with `dbg immortal`, so the damage amount was not seen); both players can hurt and kill the thrower.
