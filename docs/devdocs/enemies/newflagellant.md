# Flagellant (`NewFlagellant`)

| | |
| --- | --- |
| Spawn targets | `flagellant` (`Flagellant` / `EN01`), `newflagellant` (`NewFlagellant` / `EN01`) |
| Handler | `NewFlagellantEnemySyncHandler.cs` |
| Status | Validated (user, B10: patrol, perception of the guest, self-harm, attacks, parry). Parry core (B21): partly validated |
| Combat | R X |
| Parry | two-way core (`a1ff0e4`) |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | yes (its own vanilla rule is the source of `EnemyReach`) |

Two prefabs, one class and ID: `flagellant` has life 50 and strength 20, `newflagellant` 100 and 10. The older `flagellantb` is a different class: [flagellantb.md](flagellantb.md).

## Vanilla

- No tree: `NewFlagellantBehaviour.OnUpdate` and a code `StateMachine` run Idle, Patrol (`WALK`), Chase (`RUN`), Attack, Hurt, Falling and Death (the last also serves as the parry pause). Every state reads `Enemy.Target` live.
- Idle and Patrol start a chase only if `CanSeeTarget() && CanReachPlayer()`. `CanReachPosition`: height difference over 4 → false; else 10 samples from the position plus 0.25 up toward the target's x at the same height, each needing floor 1 unit below (`MotionChecker.HitsFloorInPosition`). Chase gives up beyond 10.
- **Attack:** in range (< 3) the fast attack (`FASTATTACK`) one time in three, else the heavy one (`ATTACK`), on a 2 s cooldown; clip events hit with that attack's weapon and step it forward (an `EntityDisplacement` tween).
- **Parry:** `Parry` clears `IsAttacking`, sets `IS_PARRIED` (the stagger; **no** `GotParry`, only its `Execution` sets that) and a private `_parryRecoverTime = maxParryTime` (2 s) that holds the AI, also after a riposte (damage, then `Behaviour.Damage` → Hurt with `flinchDuringAttacks` on, and `IS_PARRIED` off; the timer keeps counting, so the AI pause outlasts the pose). Recovery: private `CheckParryCounter` → `IS_PARRIED` off, Idle; no `ParryBehaviour`.
- Sets `_targetIsDead` when the local player dies (death plan D0).

## Sync design

- **Authority:** vanilla; the vision cone sees puppets (`VisionConeRemotePlayerPatch`), so remote players draw chases and attacks.
- **Followers:** behaviour and state machine off. Walking flag = `WALK`; SpecialState: 1 running, 2–5 an attack (heavy or fast, in two alternating sets: the host flips the set on every attack clip start, so two attacks with no snapshot between them still replay twice), 6 parried, 7 falling (`FALL`, then `LAND`). A follower skips its own forward step (`NewFlagellantFollowerDisplacementPatch`), the unused `Dash`, and the hurt turn toward its local Penitent (`NewFlagellantFollowerLookPatch`).
- **Hits:** `HURT` and blink (vanilla flinches even mid-attack).
- **Parry (core):** `IsParried` = `IS_PARRIED`. On followers the handler runs the 2 s timer for its own player's parry; its end always clears the stagger, so the core reports the recovery. The host mirrors with `IS_PARRIED` and the timer; `NewFlagellantParryCounterPatch` holds only the timer's final recovery step while mirroring, so a riposte keeps the vanilla pause. A parry on the host's copy reaches followers as SpecialState 6 (a follower not mid-attack is put into `ParryReaction` directly). An attack starting while the copy is staggered by its local player is not replayed.
- **Death:** `DEATH` once (Any State can restart it); the clip's `Dispose` event deactivates it.
- `dbg enemies` shows state, target, distance, facing, behaviour on, attack cooldown, memory, `canSee`, `canReach`, clip and lerping (`32b5b2c`).

## Vanilla quirks (not fixing)

- **Overlap stall:** with the guest standing inside it (d=0.37) it stood still. Dump: `state=Idle, target=local, canSee=True, canReach=False`, at a step edge: the vanilla ledge guard with the local Penitent as target. Rare (contact damage pushes the player off; `dbg immortal` lets you stand in it). User triage: rare, cosmetic, ends when anyone moves.

## Open

- B21: the about 2 s pause after a non-lethal guest riposte; the host parry with the guest's hits; FastAttack seen on both screens; reach rule (B25); two-person items.
- Watch: the last frame of an attack sometimes showed flipped when a player dodged past it, on the guest's screen only (B21). Not seen again on later builds with no targeted change. Likely, unconfirmed: the replayed attack runs about a snapshot behind, so the host's turn arrives while the guest's clip is on its last frame.
- Hand-over: fixes itself within 2 s (idle → patrol).

## History

- `fd4e384` (B10): ledge fall not seen; a guest parry was local only.
- `a1ff0e4` (B21): onto the core. Seen: regression, death, mirror with a lethal riposte (`enemy died`); logs one `NewFlagellant host mirrors parry` and one end per guest parry. A parry that ended without a riposte (the parrying player was hit in the same moment, which cancels it in vanilla too) recovered on both screens together.
