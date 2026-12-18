# Boomerang thrower (`RangedBoomerang`)

| | |
| --- | --- |
| Spawn targets | `rangedboomerang` (`RangedBoomerang` / `EN17`), `rangedboomerangb` (`RangedBoomerang_Var` / `EV22`) |
| Handler | `RangedBoomerangEnemySyncHandler.cs` |
| Status | Validated (user, B7) |
| Combat | EN17 —; EV22 X |
| Parry | none (its boomerang can be parried by the player, vanilla) |
| Execution | EV22 disabled online |
| Reach rule | no |

## Vanilla

Tree (`RangedBoomerang.asset`): within `ActivationDistance` (12) of a target its vision cone sees, throw when the 2 s cooldown allows, else idle; out of range, wander (EN17) or stand (EV22, `doPatrol` off). Distance, sight and the throw read `Enemy.Target` live. The behaviour's own `Update` starts the tree once in range (`Awaken`) and counts the cooldown; `RangedBoomerang.OnStart` turns the component on. The throw clip's event throws a boomerang that flies out, brakes and returns to the throw point; its return raises `RECOVER`; it damages only its own client's Penitent. The throw reads `RangedBoomerangAttack.target`, which only vanilla `Attack()` sets. `RangedBoomerangRecoverBehaviour.OnStateExit` turns it toward the local Penitent. No hurt animation. EV22's controller has `DEATH` as a trigger where vanilla `Death()` sets a bool.

## Sync design

- **Authority:** vanilla against the committed target (puppets via `VisionConeRemotePlayerPatch`).
- **Followers:** behaviour kept off (re-checked every frame, a cheap flag test, in case `OnStart` runs after the demotion); walk/stop and turn from snapshots; each throw replayed (`ATTACK`). `RangedBoomerangAimPatch` aims a follower's throw at the nearest player it faces (`EnemyPlayerTargets`) and keeps the host's aim unless that player left (a follower would otherwise throw at nothing and never recover). `RangedBoomerangRecoverExitTargetPatch`: the host turns toward its target, a follower leaves facing to snapshots. A throw packet arriving while the previous boomerang is out waits for its recovery.
- Hits flash. Death: vanilla `Behaviour.Death()` (so EV22 dies exactly as offline); the clip exit destroys it.
- Hand-over (`911c10d`): a promoted follower stops first (the snapshots' `WALK` would stay held until its tree starts).

## Open

- Not reported: EV22's killing hit online (it should just kill, no execution).
- Hand-over not testable with the spawner (a debug enemy does not outlive its spawner leaving).

## History

- `b5efc13` (B7, tested on `e0df906`): the wanderer wanders, B stands still; both see the guest alone, throw at them, hurt them with the boomerang and on contact; the boomerang can be parried; no flip; repeated throws match.
