# Jar thrower (`JarThrower`)

| | |
| --- | --- |
| Spawn targets | `jarthrower` (`JarThrower` / `EN32`) |
| Handler | `JarThrowerEnemySyncHandler.cs` |
| Status | Validated (user, B13), wander and drink-heal included |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Code state machine: wander, drink-heal, chase hops on a jump curve (`UseJumpCurve`, a clip event), jump-and-throw at the apex (`ThrowJar`, clip event). `JarThrowerAnimator.OnUpdate` drives `GROUNDED`/`REACH_MAX_HEIGHT` from physics. A jar checks the Penitent tag. Its AI is enabled by the player-spawn signal.

## Sync design

- **Authority:** vanilla state machine against EnemySync's target.
- **Followers:** state machine, controller and `JarThrowerAnimator` off; position from snapshots; the authority's animator state from SpecialState (Idle, Walk, Run, Drink, the jump states and the attack-jump states), with the animator bools set to match. The jump curve is blocked on followers.
- **Jars:** each throw is relayed; a follower throws its own jar at the nearest player it faces, which hurts only its local Penitent; the clip-event throw is dropped there.
- Healing changes life on the authority only (health snapshots carry it). Hits flash. Death: `DEATH` plus the Death clip on followers (its event deactivates the object).
- The clip events were inferred from code (the clips are not in the prefab export): if a follower never throws or jumps oddly, suspect them first.

## History

- `23aab5f`, `67f09e1` (B13). The first test's apex hang on the guest was the SpecialState cap (phases up to 11), removed in protocol 20.
