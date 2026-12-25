# Menina (`Menina`)

| | |
| --- | --- |
| Spawn targets | `menina` (`Menina` / `EN15`) |
| Handler | `MeninaEnemySyncHandler.cs` |
| Status | Validated (user, B11): guest-alone wake and attack, steps, animations, death |
| Combat | X |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

The class also backs Isabel (EV26), LionHead (EV19), the prison Menina and the demake Menina: registering it syncs them in their own scenes (untested, not debug-spawnable; Isabel goes from Idle straight to Attack).

## Vanilla

No tree: `MeninaBehaviour` and a code `StateMachine` run Backwards (dormant until it first hears a player, then walks back to its start), Chase (a player heard: step forward) and Attack (a player seen: every `AttackCooldown`, 1.75 s, a smash or a quick single step forward or back). It never turns. Senses: hearing and visual sensors (local Penitent collider only). Movement comes from the walk clips: `MeninaWalkBehaviour` sets the NPC input while `STEP_FWD`/`STEP_BCK` is held. The smash's `AttackEvent` spawns ground waves. Vanilla's heavy contact damage during a quick forward step never takes effect (built once in `OnStart`). No hurt animation. `OnDeath` is subscribed in `OnStart`.

## Sync design

- **Authority:** vanilla; `PlayerHeard`/`PlayerSeen` also driven from puppets (`EnemyRemotePerception`).
- **Followers:** behaviour and state machine off. SpecialState: 1 step forward, 2 step back, 3 and 4 the quick single steps (vanilla plays them at 1.5× animator speed), 5 smash (`ATTACK`; the follower's own clip hits and spawns its own waves against its local Penitent). `MeninaFollowerWalkPatch` skips `MeninaWalkBehaviour` on followers (an instance-id set lookup per walking frame). Two smashes are always at least 1.75 s apart, so a state change replays each one.
- Hits blink. Death: as vanilla `OnDeath` (`DEATH`, sprite collider off) once; the clip exit destroys it.
- Hand-over (`911c10d`): a promoted follower lowers the mirrored `STEP_*` bools, attack trigger and quick-step speed (a dormant copy kept stepping with no ledge check) and is marked awake if it mirrored any movement.
- Debug spawns face the requester: it never turns, so spawned facing away it stayed dormant.

## Open

- Hand-over not testable with the spawner; retest with an authored Menina (or Isabel or LionHead) if met.

## History

- `0a46d20` (B11).
