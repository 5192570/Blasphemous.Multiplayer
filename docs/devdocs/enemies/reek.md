# Reek (`ExplodingEnemy`)

| | |
| --- | --- |
| Spawn targets | `reek` (`Reek` / `EN08`) |
| Handler | `ReekEnemySyncHandler.cs` |
| Status | Validated (user, B2): walk, turn, contact damage, no online despawn, death and blast on both screens with either player killing |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

`ExplodingEnemyBehaviour.OnUpdate` starts the tree when `Enemy.Target` is within `ActivationDistance`; `TargetCanBeVisible` uses the vision cone. Contact damage from its `AttackArea`. Death is an explosion: `CHARGE_EXPLOSION`, then the Explode clip fires a heavy full-strength area attack and its exit destroys the object. It despawns after 2 s off the local camera (`VANISH`). `ExplodingEnemyBehaviour.ExplodingEnemy` is set only in `OnStart`.

## Sync design

Fool-shaped.

- **Authority:** runs the tree against the committed target (the vision cone sees puppets).
- **Followers:** tree stopped, behaviour off, walk/stop from snapshots, turn like vanilla `LookAtTarget` (facing without sprite flip, play `TURN`; the clip exit flips it). Contact damage works on every copy.
- **Hits:** `HURT` (`SyncHitOnDamage`; it never enters `EntityStates.Hurt`).
- **Death:** every copy plays the explosion once; puppets have no collider, so each blast hits only its local Penitent. `ApplyDeath` clears pending `HURT`/`TURN`/`VANISH`/`CHARGE_EXPLOSION` and plays `ChargeExplosion` directly.
- The off-camera vanish is skipped online for synced reeks (`ReekOnlineVanishPatch`; the host's camera is not the guest's), and also once the death presentation runs.
- The handler sets `ExplodingEnemy` on attach. Summoned reeks (ReekLeader pool) have no sync identity and stay vanilla.

## Open

- Hand-over leftover (code reading): walks in place until its AI wakes. See [../BACKLOG.md](../BACKLOG.md#open-issues).

## History

- Death desync (`f89dd38`, `7c56ff4`): the guest's copy sometimes stood dead after the host's explosion (unhittable, contact damage on). `[ReekDeathDiag]` showed two causes: (1) the guest's killing hit played `HURT` on a copy already in Hurt, the pending trigger blocked `CHARGE_EXPLOSION`, and the copy returned to Idle; (2) far from the reek, the off-camera `VANISH` fired just after the death and replaced the explosion. Fixed as above; retested with one kill by each player at a distance; the diagnostic was removed. This is the lesson recorded in "Adding a synced enemy".
- `482aae0` (A3): no access exceptions; no vanish off camera online.
