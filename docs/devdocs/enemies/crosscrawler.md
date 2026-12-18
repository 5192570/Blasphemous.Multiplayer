# Cross crawler (`CrossCrawler`)

| | |
| --- | --- |
| Spawn targets | `crosscrawler` (`CrossCrawler` / `EN13`) |
| Handler | `CrossCrawlerEnemySyncHandler.cs` |
| Status | Validated (user), chasing the guest included |
| Combat | H X |
| Parry | none (its attack is Heavy: a parry becomes a guard slide, user-observed) |
| Execution | disabled online (a killing heavy hit kills); offline unchanged |
| Reach rule | no |

## Vanilla

Tree: `GetTarget → CanSeeTarget → Chase(target) / Attack / Idle`. `GetTarget` sits under a once-only `Filter`, so the tree's `target` variable keeps the first player. `CrossCrawlerBehaviour.Wander/Chase(Transform)` throw `NotImplementedException`. Has a spawn configurator override.

## Sync design

Fool-shaped.

- **Authority:** runs the tree. `CrossCrawlerChaseTargetPatch`: `Chase` uses the live `Entity.Target` (the first test showed it walking only to the host and hitting a guest only in its way). `CanSeeTarget` accepts a puppet target with the same distance and angle test and a clear line (vanilla needs a `Penitent`-layer hit).
- **Followers:** walk and stop from snapshots, turn with vanilla `LookAtTarget`, replay attacks, blink on hits, play `Behaviour.Death()`.

## Open

- Hand-over leftover (code reading): a promoted follower walks in place until its AI wakes. See [../BACKLOG.md](../BACKLOG.md#open-issues).
