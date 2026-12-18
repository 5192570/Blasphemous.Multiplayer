# Jumper (`Jumper`)

| | |
| --- | --- |
| Spawn targets | `jumper` (`Jumper` / `EN22`), `jumperb` (`JumperVariant` / `EV24`) |
| Handler | `JumperEnemySyncHandler.cs` |
| Status | Validated (user), both variants |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

No tree: it jumps at `Enemy.Target`. Physics-driven (`JumperAnimator` reads the controller). Sets `IsPlayerDead` when the local player dies (death plan D0).

## Sync design

- **Authority:** jumps at the committed nearest player, so remote players trigger jumps with no perception patch.
- **Followers:** controller and `JumperAnimator` off; position from snapshots; the jump phase (Idle, Ready, Ascending, Max, Descending, Landing) as SpecialState, played with `Animator.Play`. The follower's `IsGrounded` follows the phase so its airborne attack area hits its local Penitent.

## History

- Peak hang: the follower hung at the jump peak until about a second after the host landed. `[JumperDiag]` showed the SpecialState byte capped at 0–2 in the client sender, receiver and server relay, so every snapshot during phases 3–5 was dropped. Fixed in protocol 17 (`ab9340e`, cap 7), then the cap was removed in protocol 20. `[JumperDiag]` is off again.
