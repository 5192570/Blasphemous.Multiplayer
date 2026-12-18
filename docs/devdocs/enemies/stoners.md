# Stone thrower (`Stoners`)

| | |
| --- | --- |
| Spawn targets | `stoners` (`Stoners` / `EN05`) |
| Handler | `StonersEnemySyncHandler.cs` |
| Status | Validated (user), remote perception included (a guest alone wakes it and draws throws) |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Stationary. Buried until it senses a player, then raised; throws rocks on a 2–5 s cadence. Its graph's `IsRaised`/`IsVisible` are bound to `StonerBehaviour` properties.

## Sync design

- **Authority:** runs the vanilla tree. When a puppet is in the hearing sensor, the handler wakes it like the raise branch (`IsRaised = true`, `Raise`); it throws at a puppet in the vision sensor on the tree's cadence only while the host's Penitent is not in that sensor.
- **Followers:** mirror Buried/Raised, throws (`EnemyAttack` → native `ATTACK`), facing, hurt and death.
- Spawns on the floor (it never moves to the floor itself).
