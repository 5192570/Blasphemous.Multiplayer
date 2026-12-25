# Shield maiden (`ShieldMaiden`)

| | |
| --- | --- |
| Spawn targets | `shieldmaiden` (`ShieldMaiden` / `EN24`) |
| Handler | `ShieldMaidenEnemySyncHandler.cs` |
| Status | Validated (user): B4 (first port), B23 (parry core) |
| Combat | R G X (guards its front) |
| Parry | two-way core (`3f85819`) |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

- Tree (`ShieldMaiden.asset`): wander, chase a target the vision cone sees, attack in range. Its behaviour has its own `Update` (tree start once in range, parry recovery). The tree caches `GetTarget` for `Chase(Vector3)`.
- **Front guard** is animator-driven: an animation event raises the shield, the attack state lowers it. `Damage` checks `GuardHit` first.
- **Parry:** `OnParry` resets the attack lapse, sets the `PARRY` bool and a private `_parryTime = maxParryTime` (**0.6 s**); no `GotParry`. `Attack()` refuses while `_parryTime > 0`. Only the timer ends the stagger (→ `ParryRecover`, `PARRY` off → Idle); a hit (the riposte) does not.
- Overlapping enemies push apart (`MotionLerper`).

## Sync design

- **Authority:** runs the tree; `EnemyLiveChaseTargetPatch` for the cached chase target.
- **Followers:** behaviour component off; walk/stop and face from snapshots (vanilla turns are instant); each attack replayed (`ATTACK`), whose `AttackAnimationEvent` hits the follower's local Penitent. Playing the same clips, a follower guards like the host's copy; a hit resolves on the attacker's copy. Followers skip the push-apart (it fought the snapshot position). An attack packet arriving during a stagger is not replayed (the trigger would fire late).
- **Parry (core):** `IsParried` = the `PARRY` bool. On followers the handler runs the 0.6 s timer for its own player's parry; its end always clears `PARRY`, so the core reports the recovery. The host mirrors a guest's parry with `PARRY` and the timer; `ShieldMaidenParryCounterPatch` keeps the timer just above zero while mirroring, so the mirror ends only when every parrier recovered. `ApplyParriedHit` returns false: a riposte leaves the stagger to the timer, as in vanilla. A parry on the host's copy reaches followers as SpecialState 1.
- Flash on hits (`SyncHitOnDamage`), `DEATH` once.

## Open

- Two-person items: host hits it while the guest's parry holds it (stays staggered on both screens); guest parries and leaves the room.
- Watch (user): it seemed to prefer the guest over the host; possibly chance (nearest-player rule with 1.25 s commitment).
- Hand-over leftover (code reading): walks in place until its AI wakes. See [../BACKLOG.md](../BACKLOG.md#open-issues).

## History

- `6562f3f` (B4): guard for both players, attacks, host parry mirrored, guest parry local only, no jitter near other enemies, death.
- `3f85819` (B23): two-way parry. Passed (user): regression, guest parry on both screens with recovery about 0.6 s after, host parry with guest hits landing, death, logs (`ShieldMaiden host mirrors parry`, then `parry mirror ended: Cracky recovered`, never `riposte`).
