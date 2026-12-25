# Bishop (`Bishop`)

| | |
| --- | --- |
| Spawn targets | `bishop` (`Bishop` / `EN14`) |
| Handler | `BishopEnemySyncHandler.cs` |
| Status | Validated (user, B5) |
| Combat | X |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

Tree (`BishopBT`): while `PlayerHeard` or `PlayerSeen`, look at `Enemy.Target` and chase it, or stop and attack within `MinDistanceToTarget`; otherwise wander and turn. `Target` and `DistanceToTarget` are bound live. The sensors react only to the local Penitent. The `TURN` clip flips the facing itself when it starts. The tree calls `Attack()` on every tick in range. `HitDisplacement` is a knock-back tween. Vanilla restarts the tree after every hurt clip and when the controller re-enables in range.

## Sync design

- **Authority:** runs the tree; sensors also driven from puppets (`EnemyRemotePerception`). The attack is relayed on the Attack state's entry (`GenericEnemyAttackBehaviour`), one packet per attack. The knock-back runs on the authority only (for a remote hit, away from the nearest remote player).
- **Followers:** tree kept stopped (`BlockFollowerBehaviourStart`) but the behaviour component stays on (its methods need the `Bishop` reference its `OnStart` sets; also set on attach). Position from snapshots, `CHASING` from the walking flag, turns through the vanilla `TURN` clip, requested only from Idle or Chasing (the states with a TURN transition). The follower's `SpearAttack` event hits its local Penitent.
- Hits play `HURT` and blink. Death plays the Death clip once (its exit destroys it).

## Vanilla quirks (not fixing)

- A player it hurts is not pushed back (its hit sets `forceGuardslide`, which skips `PenitentDamageArea.HitDisplacement`), so its next quick stab lands in the hurt invulnerability and does nothing. Same offline (user, B5).

## History

- `06ebeed` (B5): all checks passed.
