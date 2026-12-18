# Legionary (`Legionary`)

| | |
| --- | --- |
| Spawn targets | `legionary` (`Legionary` / `EN34`, both prefabs) |
| Handler | `LegionaryEnemySyncHandler.cs` |
| Status | Validated (user, B19), except the two-person items |
| Combat | R G (guards normal hits; takes damage only in attack windows and after a parry) |
| Parry | two-way core (the core's first user, `8fcff86`) |
| Execution | not executable (`IsExecutable` off); the handler disables it online anyway |
| Reach rule | no |

## Vanilla

- Code `StateMachine`: Wander until the vision cone sees `Enemy.Target`, then Attack: chase with `RUN`, a random `LIGHT_ATTACK` or `SPIN_ATTACK` within `MinDistanceAttack`.
- Takes damage only while `CanTakeDamage`, which the attack clips open and close and a parry opens; the clips also raise its shield, lunge it with the `MotionLerper` and arm the weapons. Normal hits are guarded (probe: 30 damage per riposte, 150 with `dbg attack 5`).
- `HURT` on a hit; the `MaxHitsWhileHurt`-th closes it and raises `SUMMON_ATTACK` (Taunt, whose `TauntImpact` event calls lightning on the target).
- Only the light attack is parryable: Parry state, recovered after 0.75 s by `ParryBehaviour` → `Alive`. `Legionary.Damage` on a parried copy closes `CanTakeDamage` and clears `GotParry`.
- A guarded spin (heavy hit, guard slide) cuts its lunge short (`OnAttackGuarded`: a 1-unit drift forward over 1 s).
- `LegionaryBalanceImporter` replaces `Stats.Life` in its own `Start` (the HP label rebinds once). No execution prefab. `OnDeathPlayer` stops its AI when the local player dies (death plan D0).

## Sync design

- **Authority:** runs it against EnemySync's target.
- **Followers:** state machine and controller off, snapshots followed, animator state replayed from SpecialState (low nibble: Idle/Walk/Run as bools; LightAttack, SpinAttack, Hurt, Taunt, Parry, Death played directly; bits 4–6: an action-entry counter so repeats replay). The clips run with their events, so its weapons, attack windows and shield act for the follower's local player; its lunges, guarded push-back and clip-exit turn are skipped. Its lightning strikes the nearest player (`EnemyPlayerTargets`).
- **Hurt:** a follower's own hit plays Hurt at once; the hurt count and the summon are the authority's (`ApplyAuthoritativeDamageReaction` runs `Behaviour.Damage`, then settles a HURT/SUMMON trigger the current state cannot take).
- **Spin guard** (`2508098`, `73704a9`, protocol 21): a follower's guard of the spin is sent to the authority (`EnemyPropEvent` op 2), which runs vanilla `OnAttackGuarded` while still spinning; logs `[EnemyGuardSync] Legionary: local guard of its spin sent` / `spin cut short: Cracky guarded it`.
- **Parry (core):** a follower owner reports parried, then normal once its copy is no longer parried (polled); the host mirrors `GotParry`, the Parry state and the open damage window without native calls, its own recovery suppressed. A parry in the authority's phase also opens a follower copy until the phase ends.
- Hits flash. Death: `DEATH`; the clip deactivates it.

## Open

Two-person items (need someone on each screen): host parries while the guest hits during the stagger; host hits it while the guest's parry holds it (`4e84c47`: on the guest's screen it leaves the parry pose at once; guest log `own parry ended by the authority's hit`); guest parries and leaves before it recovers (host recovers within half a second; `parry mirror ended: the parriers left the room`).

## History

- B19 (`16a5534`, `4c4b706`, `8fcff86`, `4e84c47`, `2508098`, `73704a9`). Passed (user): walking, chasing, both attacks and lunges match, two light attacks replay twice, it wanders when it sees no player; reacts to the guest alone; guest parry (three runs, about 30 parries) staggers both screens, riposte damage agrees, it resumes; host parry and riposte; third hit while hurt taunts on both screens and the lightning strikes its target; death either way (guest's lethal riposte: `parry mirror ended: enemy died`); logs one `mirrors parry` and one `ended` line per guest parry; spin guard (11 guards sent, 11 applied, none dropped).
- HP label stuck at full (importer replacing `Stats.Life`): fixed, validated.
