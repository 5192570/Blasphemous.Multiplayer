# Axe roller (`AxeRoller`)

| | |
| --- | --- |
| Spawn targets | `axeroller` (`AxeRoller` / `EN201`) |
| Handler | `AxeRollerEnemySyncHandler.cs` |
| Status | Validated (user, B18), shared axe destruction and equal notice range included |
| Combat | X |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

No tree: `AxeRollerBehaviour.OnUpdate` rolls at a target in its vision cone within `EscapeDistance` (`ROLLING`; the roll clip's `StartMoving` event calls `Roll()`, which arms the rolling melee), stops at `MaxRollingTime` or a wall or ledge, faces the target and, on a cooldown, raises `ATTACK`; the clip's `LaunchProjectile` event throws a curved axe aimed at `Core.Logic.Penitent`. A hit plays a 0.55 s `DOMoveX` hurt push and can roll it away. The Attack state's `GenericEnemyAttackBehaviour` only sets `IsAttacking`.

## Sync design

- **Authority:** vanilla against the committed target (puppets via `VisionConeRemotePlayerPatch`). `AxeRollerAimPatch` aims the authority's axe at its target and a follower's at the nearest player it faces (vanilla distance clamp kept), and captures axes for `EnemyShotTracker` (shared destruction, like the roller).
- **Followers:** behaviour and controller off, snapshots followed. SpecialState bit 0 `IsRolling` (`ROLLING`; the follower's own clip events arm its melee against its local Penitent; `StopMovement` when it ends), bit 1 `IsHurting` (`HURT` once). The hurt push and roll-away run on the authority only (patched off on followers); a remote hit on the authority pushes away from the nearest remote player. The behaviour's `Roller` field is set by reflection (a behaviour disabled before its first frame never runs `OnStart`, and the clip events need it). Throws relayed.
- `StartMoving`, `StopMoving` and `LaunchProjectile` have no caller in code, so they are clip events (inferred): if a follower's roll never hurts or it never throws, suspect them first.

## Open

- Not mirrored: the authority rolling back when a guest guards its roll.

## History

- `da2a2e3`, `2caedfd` (B18): all items passed.
