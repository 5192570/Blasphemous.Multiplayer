# Bell carrier (`BellCarrier`)

| | |
| --- | --- |
| Spawn targets | `bellcarrier` (`Bell Carrier` / `EN03`) |
| Handler | `BellCarrierEnemySyncHandler.cs` |
| Status | Validated (user, B16); wall crash not yet seen |
| Combat | front guarded (user, B16; the old spawn table listed it as —) |
| Parry | none |
| Execution | not executable (prefab); the handler also disables it online |
| Reach rule | no |

## Vanilla

Behaviour tree woken by `CheckTrigger2D` sensors; the charge is gated by a 15-unit forward raycast for the Penitent tag (`TargetInLine`). State behaviours drive movement and facing: StartRun → StartMovement, Running's input, Idle's TurnAround, TurnAround's exit reverse, WallCrash's `MotionLerper` push. Contact attack only while Running (`IsChasing`). Front guarded. `BellCarrier.OnUpdate` re-enables the controller every frame.

## Sync design

- **Authority:** vanilla tree. Its `CheckTrigger2D` nodes see puppets through `RemoteTriggerSensorBridge`; `EnemyRemotePerception` drives `PlayerHeard`/`PlayerSeen`; `BellCarrierTargetInLinePatch` repeats the raycast for a puppet ahead with nothing hit before it.
- **Followers:** tree stopped, behaviour off; controller on with no input (it is re-enabled every frame anyway). The self-moving state behaviours above are skipped. SpecialState: animator state (low nibble), `CHASING`, `TargetInLine`, `IsChasing` (enables the contact attack area, so a follower's Running copy hurts its own local Penitent).
- Front hits stay guarded locally, so only back hits are reported. A remote back hit on the authority flashes and sets `IsHurt`. Death: `DEATH`; the Death state destroys it.

## Vanilla quirks (not fixing)

- While charging it keeps going toward a far player in line ahead even with the other player right behind it: the charge continues while **any** Penitent-tagged player is the first thing in its ray, and it turns only once it stops (user, B16; left as is).

## Open

- **Retest:** the wall crash, where there are walls on both sides (crash animation, push-back and turn on both screens).

## History

- `1c701eb` (B16): syncs, detects the guest, front guarded.
