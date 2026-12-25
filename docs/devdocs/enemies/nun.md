# Nun (`Nun`)

| | |
| --- | --- |
| Spawn targets | `nun` (`Nun` / `EN12`) |
| Handler | `NunEnemySyncHandler.cs` |
| Status | Validated (user, B3): chase of the guest, attacks, facing after attacks, death |
| Combat | X |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

`NunBehaviour.OnUpdate` starts the tree once when `Enemy.Target` is within `ActivationDistance`. The tree caches `GetTarget` once (Filter, max 1) and passes it to `Chase(Vector3)`; `DistanceToTarget` and `TargetCanBeVisible` read `Enemy.Target`. `NunAttackBehaviour.OnStateExit` turns it toward the **local** Penitent after every attack. No hurt animation.

## Sync design

Cross-crawler shape.

- **Authority:** runs the tree. `EnemyLiveChaseTargetPatch`: the chase follows the committed player. `NunAttackExitTargetPatch`: after an attack the host turns toward its committed target and a follower leaves facing to snapshots.
- **Followers:** behaviour off, walk/stop and turn from snapshots (vanilla turn: facing without sprite flip plus `TURN`; the clip exit flips it), each attack replayed (`ATTACK`); the attack area follows the clip's root motion and hits the follower's local Penitent.
- **Hits** blink (`SyncHitOnDamage`). **Death:** `Behaviour.Death()` (tree off, `DEATH`, attack area off); the clip exit destroys it.

## Open

- Hand-over leftover (code reading): walks in place until its AI wakes. See [../BACKLOG.md](../BACKLOG.md#open-issues).

## History

- `4f87de2` (B3).
