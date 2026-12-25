# Acolyte (`Acolyte`)

| | |
| --- | --- |
| Spawn targets | `acolyte` (`Acolyte` / `EN02`), `acolyteb` (`AcolyteVariant_B` / `EV02`) |
| Handler | `AcolyteEnemySyncHandler.cs` |
| Status | Validated (user), both variants. Parry core: validated for `acolyte` (B24); `acolyteb` parry and the log item open. Reach rule turn validated (B25) |
| Combat | `acolyte` R X; `acolyteb` H X (its attack is Heavy, so a parry becomes a guard slide, user-observed) |
| Parry | two-way core (`8413bd0`) |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | yes |

## Vanilla

- **Tree** (`AcolyteBehaviourTree`): sensors → `CanSeeTarget` → `readyToChase` → `IsTargetOnRange` → attack; chases only while `IsGrounded` (floor ahead), else Idle (its ledge guard).
- **Senses:** NodeCanvas `CheckTrigger2D` (TriggerStay, tag Penitent) on its visual and hearing sensors saves the toucher into `penitentTransform` (bound to `AcolyteBehaviour.Target`). Its "sight" (`TargetOnSight`) is a 10-unit ray **forward** from the attack area: a player behind it is never seen.
- **Pivot** about 1.7 above its feet; its floor-ahead probe starts two collider extents down. Floor probe depth: 0.4 for `acolyte`, **2** for `acolyteb` (B steps off ledges).
- **Movement:** `PlatformCharacterController` with gravity, plus a `MotionLerper` for lunges and hit displacement.
- **Parry:** `Acolyte.Parry` sets `GotParry`, stops its lerp; `AcolyteBehaviour.Parry` plays `ParryReaction` at animator speed 1.75, shakes the camera, **stops the tree**, and lerps toward the **local** Penitent (`AdjustParryDistance`; a mirror must not run it). Recovery: `ParryBehaviour` on `ParryReaction` (1 s, both controllers) → `Alive` (layer Enemy, sprite on, Idle, speed 1, life to half base, `StartBehaviour`; it leaves `GotParry` on). As for the old flagellant, `ParryReaction` does exit, through this `Alive`. Riposte: `Damage` (outside its Attack state) takes damage, flashes, plays Damage, clears `GotParry`, `StartBehaviour`.

## Sync design

- **Authority:** runs the tree. Its sensors are registered with `RemoteTriggerSensorBridge`; `VisionConeRemotePlayerPatch` applies; `CanSeeTarget` also tests the tree's own target when it differs from `Enemy.Target`.
- **Followers:** tree stopped (vanilla restarts are blocked: `EnemyFollowerBehaviourStartGuard` after a parry's `Damage` and `EnablePhysics`), walk/idle from snapshots, attacks replayed (`ATTACK` bool; the attack window hits the follower's local Penitent), hurt trigger plus flash (`SyncHitOnDamage`), vanilla death.
- **Parry (core):** SpecialState 1 = `GotParry`. `BeginParryMirror`: not attacking, `GotParry`, stop lerp and movement, stop the tree (remembered), `ParryReaction` at 1.75. `EndParryMirror(restore)`: `GotParry` off, Idle, speed 1; restarts the tree only if the mirror stopped it, the acolyte lives and this copy is the authority. `ApplyParriedHit`: `GotParry` off, ends the stagger. A follower's own parry ignores snapshots and attack replays while it owns it; the host's parried state is not replayed for 0.5 s after the guest's own stagger ends (the report is in flight). `AcolyteAlivePatch` keeps a follower's life and clears `GotParry` online.
- **Reach rule:** see [../architecture/ENEMY_SYNC.md](../architecture/ENEMY_SYNC.md#targeting-authority). `dbg enemies` shows tree, target, tree target, facing, attacking, on sight, on range, floor ahead, parry flag, animator state and who each sensor holds.

## Vanilla quirks (not fixing)

- **`acolyteb` walks on air** past a step edge (user, both screens; still there with the host offline, same enemy). It is tuned to step off ledges (2-unit floor probe) and its controller apparently stands on the corner. The mod never touches its physics.

## Open

- `acolyteb`: one guest parry; host log shows one `Acolyte host mirrors parry` and one `parry mirror ended` per guest parry. Two-person items. See [../TESTING.md](../TESTING.md).
- Reach rule: no wind-up toward the ledge before turning (`2375b16`), climbing up, both below, flat-ground regression (B25).

## History

- First port: Fool-shaped, parry local only; the next replay cleared `ParryReaction`.
- `8413bd0`: parry onto the core (B24 passed for `acolyte`: regression, guest parry on both screens, host parry with guest hits landing; no HP jump to half).
- Ledge stall (B24 report): on an upper step at a ledge with the guest below in front and the host behind on its step, it faced the guest and idled. Vanilla rules (ledge guard, forward sight), first classed as not fixing; then fixed as a co-op exception by the reach rule: `e12efd3` (rule), `10226cf` (measure from the floor under the pivot: every player read unreachable), `86dcc76` (turn to the reachable target when only an unreachable one is sensed), `2375b16` (no commitment to an unreachable player), `75352ad` (also turn when the reachable target is only heard from behind). Passed (user, `75352ad`): it turns and chases the player on its step.
- When the host left mid-stall, the guest's copy took over and attacked the guest below at about 4 units, hitting: a player just below a ledge can be in its attack range (user). Possible refinement, not coded: count "in attack range" as reachable.
