# Flagellant B (`Flagellant`, the older class)

| | |
| --- | --- |
| Spawn targets | `flagellantb` (`FlagellantVariant_B` / `EV01`) |
| Handler | `FlagellantEnemySyncHandler.cs` |
| Status | Validated (user): B12 (first port), B22 (parry core and two-player targeting), except the guest-leave item |
| Combat | R X |
| Parry | two-way core (`b928dbe`) |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | yes |

The excluded `OldFlagellant` prefab (no ID) shares this class. The newer `flagellant`/`newflagellant` are [newflagellant.md](newflagellant.md).

## Vanilla

- **Tree** (`FlagellantVariant_B_BehaviourTree`), Acolyte-shaped: `CheckTrigger2D` on the vision and hearing sensors saves `penitentTransform`; then `CheckLOS2D` (layer mask 256, level geometry) → `readyToChase` → distance ≤ `minDistanceAttack` (3) → attack (`timeAttacking` 0.25); else, with no trap detected, `CheckLOS2D` on the **Enemy** layer and `IsGrounded` → chase, else idle. Wander reverses at ledges. Bools `WALK`/`CHASING`/`ATTACK`/`GROUNDED`, trigger `HURT`; `ParryReaction` and `Death` played directly.
- **Moveset:** one attack state (`Attack`, one clip, looping while `ATTACK` holds; vanilla re-aims at each loop start). No second attack in its animator or code; the fast double attack belongs to the new flagellant.
- **Death:** Hurt → Overthrow → Death (each forwards once dead; the Death clip destroys it).
- **Parry:** `GotParry` on, `ParryReaction` clip. Recovery: `ParryBehaviour` on `ParryReaction`, 1 s → `Alive` (layer, sprite, Idle, life to half base, `StartBehaviour`; leaves `GotParry` on). The tree keeps running during the pose. (The handler's comment saying `ParryReaction` has no exit is wrong: it exits through this `Alive`.) Riposte: `Damage`, `DamageImpact` when `canBeStunLocked`, clears `GotParry`.

## Sync design

- **Authority:** vanilla tree. Sensors registered with `RemoteTriggerSensorBridge` (all its two-player rules were found on this enemy); `CheckLOS2DRemotePlayerPatch` lets the Enemy-layer line of sight pass through players' hurtboxes.
- **Followers:** tree stopped, behaviour off. Snapshots carry `WALK` (walking flag) and SpecialState 1 chasing (`CHASING`), 2 airborne (`GROUNDED` false: falling clips), 3 parried. Followers set `GROUNDED` themselves (only the stopped behaviour updates it; a false default sent attack and run into the falling clips). Attacks replay from `EnemyAttack` (`ATTACK`, hooked on `FlagellantAttackBehaviour.OnStateEnter`); each new loop is also sent as a swing (`FlagellantAttackSwingSyncPatch`). A follower skips its attack step (`MoveFlagellant`), the clip's turn toward its local Penitent, the heavy-hit knock-back and the turn toward a local attacker.
- **Hits:** `HURT` (vanilla `DamageImpact`). A remote death clears `HURT`/`OVERTHROW` and plays `Death` directly.
- **Parry (core):** `IsParried` = `GotParry`. The host mirrors with `GotParry` and `ParryReaction`, stopping the tree until the mirror ends. `FlagellantAlivePatch` clears `GotParry` in `Alive` online and keeps a follower's health. A guest's own stagger is not cut by the host's movement or attack replays; just after it ends the host's parried state is not replayed for 0.5 s. A host parry reaches followers as SpecialState 3.
- `dbg enemies`: tree, saved target, target, distance, facing, attacking, parry flag, state, bools, input, sensor contents.

## Vanilla quirks (not fixing)

- It never walks off a ledge by itself (its tree turns or stops there).

## Open

- **Guest leaves while it chases or attacks the guest** (`9ec2855`): the host's copy keeps working and logs no `NullReferenceException`/`Infinite Loop`.
- Reach rule checks (B25). Two-person items.

## History

- `04ea7de` (B12): ledge fall not seen.
- `b928dbe` (B22): parry onto the core. Passed (user): regression (wander, self-lash, chase, attacks, hurts both players; the +3 spawn drop plays falling and landing on both screens); guest parry on both screens, no HP jump to half; host parry; death; logs.
- Two-player stall, four rounds: (1) visual and hearing sensors saved different players and it turned back and forth → every sensor saves the committed player (`5bc26a4`); (2) saved target differed from the commitment → the commitment follows the sensors (`ed0a240`); (3) destroyed puppet broke the tree with `Infinite Loop` every frame → guarded reads and reset (`9ec2855`); (4) dump: saved=Cracky, target=Cracky, 3.9 away, idle 5 s, Cracky in vision → the Enemy-layer line of sight was blocked by the puppet's hurtbox → `49ceabe`, which broke the tree on spawn (a private field read threw `FieldAccessException`), fixed in `511b74b`; both players on the exact same spot → `1195457` (no player blocks sight). Passed (user).
- `f2dcc04`: rolling through it and staying close left followers idle 3–6 s while the host kept swinging (the looping clip sends one attack) → each loop relayed. Passed (user).
