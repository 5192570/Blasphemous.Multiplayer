# Bell ghost (`BellGhost`)

**Status:** built, untested in game. Spawn target `bellghost` (`BellGhostVariant_B`, EV03), the shooting variant in Mercy Dreams (22 authored spawns in `D01Z04`, four more in `D01BZ01S01`). The ramming variant (EN04) goes through the same handler but was not looked at.

## Vanilla

`BellGhost.OnUpdate` starts or pauses the behaviour tree by distance to `Enemy.Target`. `BellGhostBehaviour` caches the first target in `_target` and chases and aims at it. The shot is fired by the attack clip's `ShootAnimationEvent`. The attack exit turns it toward the local Penitent. Death: `DEATH` trigger, the clip destroys the object.

## Sync (`BellGhostEnemySyncHandler.cs`)

- Authority: vanilla tree. `Chase`, `Attack`, `Shoot` and `Ramming` are patched to use the committed player.
- Follower: tree blocked and `BellGhostBehaviour.OnUpdate` skipped; position and facing from snapshots; fade as `SpecialState` (0 shown, 1 hidden); attacks replayed from the `EnemyAttack` packet, so each client has its own projectile.
- No execution (the prefab has none).
