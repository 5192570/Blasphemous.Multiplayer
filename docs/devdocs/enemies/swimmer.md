# Swimmer (`Swimmer`)

| | |
| --- | --- |
| Spawn targets | none (authored only): `UndergroundSwimmer`, `UndergroundCaveSwimmer` / `EN28` |
| Handler | `SwimmerEnemySyncHandler.cs` |
| Status | Implemented, untested |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

Burrowed until a player is near, swims toward it, leaps out. Jump and movement are physics on `PlatformCharacterController`.

## Sync design

- **Authority:** vanilla.
- **Followers:** behaviour update skipped, controller off. SpecialState: surfaced, grounded, falling, leaping. Projectiles come from each copy's own leap.
- **Hand-over:** controller back on, pending leap dropped.

## Fixed, waiting for a retest

- First co-op session (25 December): a swimmer sometimes dug on the wrong platform on one screen. Likely cause, read from the code: the follower's platform collider stayed on and blocked the snapshot movement. It is now off on followers.

## Open

- In-game test: [../TESTING.md](../TESTING.md) SW.1 to SW.3.
