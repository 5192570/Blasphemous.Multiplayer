# Firethrower (`Firethrower`)

| | |
| --- | --- |
| Spawn targets | `firethrower` (`Firethrower` / `EN21`) |
| Handler | `FirethrowerEnemySyncHandler.cs` |
| Status | Validated (user, B6) |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Tree (`Firethrower.asset`): while free to move, chase a visible target and attack within `MinAttackDistance` once the visual sensor sees a player, else wander. The behaviour's own `Update` times the attack: `CHARGE`, then the `ATTACK` bool for `attackDuration`, then the AttackEnd clip; clip events switch three fire colliders that burn whoever stays in them. The tree caches `GetTarget` for `Chase(Vector3)`. `Wander` and `Idle` log `Firethrower: WANDER`/`IDLE` every tick, offline too. `OnDeath` is subscribed in `OnStart`.

## Sync design

- **Authority:** runs the tree; `IsPlayerSeen` also from puppets (`EnemyRemotePerception`); `EnemyLiveChaseTargetPatch`.
- **Followers:** behaviour off; the attack mirrored as SpecialState (1 charging, 2 throwing; a missed charge is played before the fire), so their own clips switch their own fire colliders, which burn the follower's local Penitent. Walk/stop and turn from snapshots (vanilla turn clip); the clips' visual placeholders are flipped (vanilla flips them only while chasing or wandering).
- A copy promoted to authority clears the private attack timers (reflection): a half-run cycle left `IsFreeToMove()` false.
- Hits blink. Death: fire and attack colliders off (a follower may never have run `OnStart`), `DEATH`; the clip's `Dispose` event deactivates it.
- `FirethrowerLogSilencer`: a transpiler removes just the two per-frame `Debug.Log` calls.

## Open

- Hand-over leftover (code reading): walks in place until its AI wakes. See [../BACKLOG.md](../BACKLOG.md#open-issues).

## History

- `1cdb4cc`, `c842a5d` (B6); the per-frame log silenced.
