# Vicious dasher (`ViciousDasher`)

| | |
| --- | --- |
| Spawn targets | `viciousdasher` (`ViciousDasher` / `EN26`) |
| Handler | `ViciousDasherEnemySyncHandler.cs` |
| Status | Validated (user): B9 (own two-way parry), B20 (parry core), except the two-person items |
| Combat | R X |
| Parry | two-way core (`fb505d5`) |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

- No tree: `ViciousDasherBehaviour.OnUpdate` switches a code `StateMachine` between Idle, Attack and Death (the last also serves as the parry and recover pause). While it sees `Enemy.Target` it faces it and dashes: the `DASH` clip's `TriggerDash` event starts a `MotionLerper` lunge of `DistanceToTarget - 1` along its facing (0.35 s), during which the ghost trail is on and the damage area off (it cannot be hit). Close to the target it holds `ATTACK`, an Attack1/Attack2 loop whose `AttackEvent` hits with its weapon.
- **Parry:** `ViciousDasherBehaviour.Parry` sets `GotParry`, clears `IsAttacking`, `IS_PARRIED` on. The AI pauses while `GotParry` or the private `_parryRecoverTime > 0`. Recovery: `ParryBehaviour` on the Parry state, **10 s** → `Alive` (layer, sprite, `IS_PARRIED` off, Idle, life to half base). Riposte: `Damage` (ignored while its lunge lerps) takes damage, clears `GotParry`, `ResetParryRecover` (a 1 s pause), `IS_PARRIED` off, flash.
- Sets `_targetIsDead` when the local player dies (death plan D0).

## Sync design

- **Authority:** vanilla against the committed target (puppets via `VisionConeRemotePlayerPatch`).
- **Followers:** behaviour and state machine off. SpecialState: 1 dash wind-up (`DASH` clip), 2 lunge (trail on, damage area off, as the lerper's callbacks do), 3 attack loop (`ATTACK` held; the follower's own clip events hit its local Penitent), 4 parried. The lunge's movement comes from snapshots: the follower's `TriggerDash` is skipped (`ViciousDasherFollowerDashPatch`). Facing is an instant turn, as vanilla `LookAtTarget`.
- **Parry (core):** `IsParried` = `GotParry`; mirror = `GotParry` (the AI holds in its pause) plus `IS_PARRIED` (snapshots carry the stagger to every follower); `ApplyParriedHit` = clear `GotParry`, `ResetParryRecover`, `IS_PARRIED` off. After its own riposte a follower holds vanilla's 1 s pause locally (`BeginLocalRecover`, from the `Damage` hook); not after a plain recovery. `ViciousDasherAlivePatch` keeps a follower's life (the recovery's life rewrite is the host's). An authority *context* change alone does not drop the mirror (it also fires on publishing flips), unlike the WheelCarrier.
- A remote hit on the host ends a parry stagger with the 1 s pause and flashes. Death: lunge stopped, trail and damage area off, `DEATH` once (its `Dispose` event deactivates it).

## Open

- Known gap: a guest's hit that lands during the host's lunge (lag) still counts (the generic damage path has no lunge check); followers have the damage area off while they show the lunge.
- Two-person items: host parries with the guest's hits landing; host hits during the guest's parry; guest parries and leaves the room.

## History

- `4247f47`, `0a9d06f`, `e6f7879` (B9): two-way parry, parry plan step 1 (user's choice over the flagellant).
- Old guest-parry bug, fixed in `0a9d06f` (validated): after a guest's riposte the follower kept attacking with no stagger. The vanilla 1 s pause runs only in the (disabled) state machine, so a mirrored `ATTACK` from an authority still in its attack loop restarted it at once. Inconsistent, most likely depending on the authority's state at that moment (not proven: no failing log). Followers now hold a local 1 s pause after a local riposte.
- `fb505d5` (B20): onto the shared core. Passed (user): wind-up, lunge and attack loop match, hits hurt the guest; guest parry staggers both screens, riposte damage agrees (70 → 40 → 10), the guest's screen pauses about a second; death; one mirror and one `riposte` end per guest parry.
