# Runner (`Runner`)

| | |
| --- | --- |
| Spawn targets | `runner` (`Runner` / `EN33`) |
| Handler | `RunnerEnemySyncHandler.cs` |
| Status | Validated (user, B1): chase of the guest, contact damage on both, turn-around, scream and frenzy |
| Combat | X |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

No tree: `RunnerBehaviour.OnUpdate` switches a `StateMachine` between Idle and Chase when the vision cone sees `Enemy.Target`. Chase sets `RUN`, heavy contact damage at full strength, and runs; a target behind plays the turn-around (`TURN_AROUND`/`TURNING`; the clip flips the facing mid-way), which ends in a random 30% scream (frenzy below half life). Contact damage (`RunnerAttack`) is its only attack. `RunnerBehaviour.Runner` is set only in `OnStart`. On the local player's death it idles and turns its behaviour off for good (death plan D0).

## Sync design

- **Authority:** vanilla against the committed target; puppets via `VisionConeRemotePlayerPatch`.
- **Followers:** behaviour and state machine off, position from snapshots. SpecialState: 0 idle, 1 running (`RUN` and heavy contact damage, so the follower hits its local Penitent as hard), 2 screaming (vanilla `Scream`, frenzy from the synced life), 3 turning (vanilla turn-around; snapshot facing waits while `TURNING`). The turn-around's random scream is skipped on followers (the authority's roll arrives as SpecialState). The handler sets `RunnerBehaviour.Runner` on attach.
- Flash on hits, `DEATH` once.

## Open

- **Known loss:** vanilla screams when its contact damage lands, but the host's copy never touches a puppet, so running over the guest does not scream on the host.
- Hand-over leftover (code reading): a promoted follower runs in place with heavy contact damage until its AI wakes. See [../BACKLOG.md](../BACKLOG.md#open-issues).

## History

- `82d9409` (B1). `482aae0` (A3): reflection fix, no access exceptions.
- Debug spawn: one `NullReferenceException` per spawn (its first frame read `Target` before the player-spawn signal); debug spawns now get the Penitent as target at creation. Retest clean (user).
