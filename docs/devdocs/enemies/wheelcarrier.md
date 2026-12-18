# Zealot (`WheelCarrier`)

| | |
| --- | --- |
| Spawn targets | `wheelcarrier` (`WheelCarrier` / `EV10`) |
| Handler | `WheelCarrierEnemySyncHandler.cs` (1,358 lines), `WheelCarrierRemotePlayerVisionPatch.cs`, `WheelCarrierVisualProbe.cs` |
| Status | Validated (user): movement, HP, attacks, death, two-way parry and riposte execution, both directions |
| Combat | R X |
| Parry | own code (the model the shared core generalised); moves onto the core last |
| Execution | **synced** (the only enemy) |
| Reach rule | no |

## Vanilla

- `Parry()` plays `Parry`; that state's `ParryBehaviour` calls `Alive()` after `RemainTimeParried` (3.5 s in its controller; the handler's comment says about 1 s, which is out of date).
- `Execution()` hides the sprite, disables the attack object, moves the enemy to the `Default` layer and instantiates a player-interactable execution prefab. Only that prefab's `StuntBehaviour` (the local Penitent performing the riposte) returns the enemy to `Alive()` after `StuntTime` (5 s).
- No execution animation of its own: the finisher is the prefab's interactor clip.

## Sync design

Full analysis: [../investigations/WHEELCARRIER_EXECUTION_CHAIN.md](../investigations/WHEELCARRIER_EXECUTION_CHAIN.md) and [../investigations/WHEELCARRIER_RIPOSTE_DESYNC.md](../investigations/WHEELCARRIER_RIPOSTE_DESYNC.md). The hard rules come from here.

- **Owner model:** the player who parried owns the episode and runs the native `Parry`/`Execution`/`Alive`. Observers (the host included) run a reversible **presentation mirror** and never those methods: a mirrored `Parry` would self-cancel after a second, a mirrored `Execution` would hand the enemy to a Penitent that never riposted, leaving it frozen.
- **Mirror ends only on an authoritative condition:** the owner's state report, death, the owner leaving, an authority hand-off, disconnect. Elapsed time only logs a warning. `WheelCarrierRemoteParryRecoveryPatch` suppresses native recovery on mirrors.
- **States** (SpecialState = combat state): 1 parried (`GotParry` + `ParryReaction`), 2 executable (a stripped clone of the execution prefab plays the stun with the enemy's sprite hidden; its `Execution` is disabled before `Start`, so it can never expire or resurrect anything).
- **Finisher:** `EnemyExecutionStarted` reuses the clone and fires its clip; the observer hides the executor's avatar (vanilla only hides the local Penitent) and restores it on every exit path. Clone side follows the owner's side via vanilla `Execution.FlipAnimation` (`6b48648`).
- **Death** stays the authoritative commit; a death during a mirrored execution is the finisher's.
- **Perception:** its own vision patch for puppets.

## Open

- **Death blink:** a one-frame stagger or blink after death, on the executing player's screen after an execution (user, still present). Death still syncs. Low priority; cause unknown. Investigate with the opt-in visual probe or frame-by-frame evidence, not guesses.
- Moves onto the shared core last, after the execution stage ([../architecture/PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md)).

## History

- A2: attack replay through the generic path validated.
- A4 (`b2ace6c`): parry and execution unchanged after parry step 0 (generic report path).
- Debug spawn validated offline (spawn, movement, parry, native execution, no Prie Dieu respawn, removal on room change) and online.
