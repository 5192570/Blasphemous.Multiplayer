# Roller (`Roller`)

| | |
| --- | --- |
| Spawn targets | `roller` (`Roller` / `EN20`) |
| Handler | `RollerEnemySyncHandler.cs` |
| Status | Validated (user, B17) |
| Combat | X |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

No tree: `RollerBehaviour.OnUpdate` rolls away in a random direction within `EscapeDistance` (`ROLLING`; damage collider and contact damage off: no hitbox while rolling), stops out of `ShotDistance` or after `MaxRollingTime`, faces `Enemy.Target` and, on a cooldown while charging or while its visual sensor touches a player, raises `ATTACK`; the Attack clip's `LaunchProjectile` event fires a straight projectile that hurts what its attack area touches.

## Sync design

- **Authority:** vanilla against EnemySync's target; puppets mirrored into both sensors (`EnemyRemotePerception`).
- **Followers:** behaviour and controller off, snapshots followed, `IsRolling` mirrored (SpecialState bit 0: `ROLLING`, damage collider, contact damage, rolling sound). Each `ATTACK` relayed; the follower's own clip fires its own projectile at its local Penitent.
- **Shared shots:** `RollerFireProjectilePatch` (vanilla `FireProjectile`, keeping the shot) hands every shot to `EnemyShotTracker`: hitting a player or a wall, or being struck down, destroys the paired copy on the other screens; expiry stays local.
- Hits blink. Death: `DEATH`, whose clip event destroys it.
- `LaunchProjectile` has no caller in code, so it is a clip event (inferred; clips not in the export): if a follower never shoots, suspect it first.

## Open

- **Deferred** (smoothness): a shot sometimes starts later on one screen, so one copy flies a little earlier.
- Not handled: a spike trap kills each copy locally (vanilla `OnTriggerEnter2D`), like any local death.

## History

- `a634b0d`, `2caedfd` (B17): rolling away, stopping, turning, reacting to the guest alone, contact damage, no hitbox while rolling, hits and death all sync. The first test left the other screen's shot flying after a hit: shared shot destruction added. Equal notice range for the guest (Penitent footprint, `2caedfd`).
