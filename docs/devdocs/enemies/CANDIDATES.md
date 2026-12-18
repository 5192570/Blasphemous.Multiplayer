# Candidates: enemies not yet synced

Regular enemies still without a handler. Spawning tiers (flyers, room-object enemies, excluded prefabs) are in [../architecture/DEBUG_TOOLS.md](../architecture/DEBUG_TOOLS.md#not-yet-spawnable-tiers).

## Assessed (decompiled code; not started, not urgent)

Suggested order: FlyingPortrait, then LanceAngel, then GhostKnight. All three are parryable (they would go on the parry core) and need the tier 2 spawner work (flyers: no floor search).

| Enemy | Effort | Why |
| --- | --- | --- |
| **FlyingPortrait** | easy–medium | State machine, horizontal flight; hangs asleep until woken. Its attack state hardcodes `Core.Logic.Penitent` (needs a target patch). Parry holds until hit (`RemainTimeParried` 10 in its controller). Executable. |
| **LanceAngel** | medium–hard | Flying, `SmoothDamp` chase, a spline reposition coroutine, a dash. Parry state until hit. |
| **GhostKnight** | medium–hard | Behaviour tree; an invisible stalker that teleports to a random side, DOTween fades, a dash, returns to its origin; stops its tree on the local Penitent's death. Parry `RemainTimeParried` 1. |

## Others not synced

Flyers and floaters (BellGhost, ChainedAngel, PatrollingFlyingEnemy), enemies that need room objects (ChimeRinger, GoldenCorpse, CauldronNun, MeltedLady/InkLady, ReekLeader, WallEnemy, Swimmers, HomingTurret, ShooterProcessioner), and the excluded set (bosses, scripted variants, demake): see the tiers table. Read each one's setup code before adding it, one at a time.
