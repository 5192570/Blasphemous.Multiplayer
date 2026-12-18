# Coward trapper (`CowardTrapper`)

| | |
| --- | --- |
| Spawn targets | `cowardtrapper` (`CowardTrapper` / `EN29`) |
| Handler | `CowardTrapperEnemySyncHandler.cs` |
| Status | Validated (user, B14), shared traps included |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

A seen target within `ActivationDistance` raises `RUN` (Scared clip), whose event calls `AnimatorInjector.Run` (a run-away coroutine, `RUNNING`); while running it drops a trap every `SpawningTrapInterval`, at most 3. `CowardTrapper.OnUpdate` re-enables the behaviour every frame. A trap hurts the Penitent tag once, breaks on a hit (`CowardTrap.Damage`) or on hurting a player (`OnEnter`), and self-breaks after 4 s. Traps are pooled and the pool is shared. It activates on the player-spawn signal.

## Sync design

- **Authority:** vanilla against EnemySync's target.
- **Followers:** `CowardTrapperBehaviour.OnUpdate` and `StartRun` skipped (disabling the component is not enough), controller off (and the prefab's `StateMachine`, restored on hand-over), snapshots followed, Idle/Scared/Run from SpecialState with `RUNNING` set to match; a playing Hurt clip finishes.
- **Traps are shared props** (`EnemyPropSync`, `EnemyPropEvent` 29, protocol 19): the authority numbers each trap in drop order from `AddTrap` and announces it with its position; followers summon the same trap there. A trap still hurts only the local Penitent (a puppet walks through), but a break on any screen is announced by whoever saw it and breaks the same trap everywhere (vanilla `Dispose` by reflection). The 4 s self-break runs on each copy. A number counts only while the trap is active and still owned by that trapper.
- Hits: `HURT` plus flash. Death: `DEATH`, whose clip event deactivates the object.

## History

- `97b4d57`, `cd9c7de` (B14): traps spawn, hurt, break on a hit and vanish on both screens; sees and hurts the guest alone; either player can kill it.
- Debug spawn works after the player-spawn signal fix.
