# Parry and execution

The shared two-way parry core, how the game's parry and execution work, and the shared execution window. Per-enemy parry details (flags, timers, riposte effect) are on each enemy's page. Hard rules: [../RULES.md](../RULES.md#hard-rules).

## Status

| Step | What | Status |
| --- | --- | --- |
| 0 | Generic report path (`EnemyStateReport` dispatched to any handler) | Validated (user, A4: WheelCarrier unchanged) |
| 1 | Core (`EnemyParrySync`) plus the legionary | Validated (user, B19), two-person items open |
| 2 | Vicious dasher onto the core (`fb505d5`) | Validated (user, B20), two-person items open |
| 3 | New flagellant (`a1ff0e4`), old flagellant (`b928dbe`), shield maiden (`3f85819`), acolyte (`8413bd0`) | Old flagellant, shield maiden, acolyte validated (B22–B24); new flagellant partly (B21) |
| 4 | **Execution window (state 2)**, all ported executable enemies, off by default | Implemented, untested |
| 5 | WheelCarrier onto the core | Plan: last |

## How the game does it (decompiled code)

### Parry

- The player's `Parry` ability parries hits that are not Heavy or Simple and not Fire, Toxic, Magic, Lightning or Contact. On success it calls the enemy's virtual `Enemy.Parry()` (through `PenitentSword.SuccessParryChance`).
- Regular enemies overriding `Parry()`: Acolyte, Flagellant (old), NewFlagellant, FlyingPortrait, GhostKnight, LanceAngel, Legionary, ShieldMaiden, ViciousDasher, WheelCarrier (bosses too, out of scope).
- The enemy staggers (usually `GotParry` plus an `IS_PARRIED`/`PARRY` animator state) and recovers on its own clock: a `ParryBehaviour` on the animator state calling `Alive()`, or a behaviour timer.
- The player's push-back is the player's own animation: already local.

### From parry to execution

`Enemy.Execution(Hit)` decides whether a hit opens an execution. It returns false at once if `IsExecutable` is off (Legionary, Isabel, LionHead). Otherwise any of these opens one:

| Route | Condition read by the game |
| --- | --- |
| Riposte | `Core.Logic.Penitent.ActiveRiposte.IsTriggeredRiposte`: the player attacked inside the riposte window after a parry |
| Heavy finishing blow | a Heavy hit that would kill, and `ExecutionController.CurrentEnemyCanBeExecuted` (a per-player kill count against a random tier from combo upgrades) |
| Lunge or charged attack | a Heavy hit while `LungeAttack.Casting` or `ReleaseChargedAttack`, and the enemy `IsAttacking` |
| Stun hits | `DamageType.Stunt`, or `OptionalStunt` when it would not kill |

When it opens one, `Execution(hit)` also **deals damage** (down to 1 life at least), then the enemy's `GetStun` spawns its execution prefab (`EntityExecution`). It stays `Enemy.StuntTime` (5 s), then the enemy recovers with half its base life. Interacting runs the finishing move, which kills.

**The window can be hit** (`Tools.Level.Interactables/Execution.cs`): the enemy is moved to the `Default` layer and hidden, but the prefab has its own `EnemyDamageArea`; after `SafeTimeThreshold` (0.5 s in the WheelCarrier and acolyte prefabs) any hit kills at once, with no finisher. Hits are ignored only during the finishing move (`Penitent.IsOnExecution`, local player).

**Key consequence:** every route reads the **local** player. Whether a hit opens an execution can only be decided on the client of the player who landed it.

### Test aids

The game's console command `execution` sets `Enemy.DebugExecutionActive` (any hit opens an execution). The mod's `dbg execution heavy|any|off` wraps both aids ([DEBUG_TOOLS.md](DEBUG_TOOLS.md)).

## Owner model (proven on the WheelCarrier)

- The player who parried **owns** the episode. Only the owner runs native `Parry`, `Execution` and `Alive`. Every other copy, the host's included, **mirrors** it as presentation.
- **Report channel:** `EnemyStateReport` (24). A guest reports its local transition; the server routes it to the scene authority, which checks scene, epoch, generation and revision, mirrors it and shares it.
- **No timers on mirrors.** Native recovery is suppressed on mirrors; the episode ends only on an authoritative condition (owner reports normal, death, owner leaves, authority change). A timeout recovery is forbidden.
- **Execution presentation:** `EnemyExecutionStarted` (25) plus a stripped clone of the execution prefab on observers. The death stays the authoritative commit.

States, reported by the owner:

| Value | Meaning | Ends when |
| --- | --- | --- |
| 0 Normal | no episode | — |
| 1 Parried | staggered by the owner's parry | the owner reports 0 or 2 |
| 2 Executable | the owner opened an execution | the owner reports 0 (stun ran out) or the enemy dies |

## The parry core (`EnemyParrySync.cs`)

Why a core: the *episode* (who owns it, reports, mirror bookkeeping, ending it) is the same for every enemy; the *presentation* (which flag freezes the AI, which state staggers, how it recovers, what `Alive` breaks) is per enemy and small. One `EnemyParrySync` per handler owns the episode (composition, like `EnemyShotTracker`); each enemy implements `IEnemyParryPresentation`:

| Member | Meaning |
| --- | --- |
| `IsParried` | the enemy's own stagger flag (`GotParry`, or the `IS_PARRIED`/`PARRY` bool) |
| `BeginParryMirror()` / `EndParryMirror(restore)` | presentation only: freeze the AI, play the stagger, open to hits; restore = what `Alive` would do, minus its side effects |
| `ApplyParriedHit()` | what the enemy's own `Damage` does to a parried copy; returns whether a hit ends the stagger (false for the shield maiden, whose timer alone ends it) |
| `OnOwnedParryEnded(byAuthority)` | the local player's own stagger ended (hold of the echo, local pauses) |

Mechanics:

- **Owner side:** `EnemyParryReportPatch` (one postfix over a table of concrete `Parry()` overrides; a base postfix would fire before the override sets its state) reports 1. The end is **polled**: in `OnSyncUpdate`, once the copy is no longer parried (riposte, recovery, anything), report 0.
- **Host side:** keeps an **owner set**: a second parrier joins, each 0 removes only its sender, a player who leaves is removed, the mirror ends when the set is empty, on a hit that ends the stagger, on authority loss, or on death. Never a timer. The multi-guest path (two guests in one stagger) needs a third player to test.
- **Recovery suppression:** `EnemyParryRecoveryPatch` skips `ParryBehaviour.OnStateUpdate` while the host mirrors, and on a follower that does not own the stagger. Behaviour-timer enemies (new flagellant, shield maiden) have their own small patch.
- **Follower `Alive` guard:** `Alive` overrides that rewrite life to half base keep the authority's life on a follower (dasher, acolyte, old flagellant). Where one still runs on a follower's own copy after its own unriposted parry, the next snapshot (every 0.08 s, health included) puts the host's life back: harmless.
- **A parry on the host's copy** reaches followers through the handler's SpecialState.
- **Riposte online:** unless the player turned [co-op executions](#execution-window-enemyexecutionsynccs) on, execution is off online (`DisableExecutionOnline`), so a riposte is a plain hit on the parried copy: normal damage report, the host's `ApplyParriedHit`, the owner's poll reports 0. No new message.

Core fixes from review (`4e84c47`): `Attach` no longer re-runs `OnAttach` for the same enemy (each report reset the core); native recovery runs only on the owner's copy; host owners are dropped when they leave the room; a guest's own stagger ends when the authority's hit cue arrives (`OnRemoteHit`), then takes the authority's latest state; `OwnsLocalParry` is exposed for ports whose stagger is not `GotParry`.

## Enemies on the core

| Enemy | Stagger flag | Native recovery | Hit ends stagger | Page |
| --- | --- | --- | --- | --- |
| Legionary | `GotParry` | `ParryBehaviour` 0.75 s | yes | [legionary](../enemies/legionary.md) |
| Vicious dasher | `GotParry` | `ParryBehaviour` 10 s, `Alive` halves life | yes (1 s pause after) | [viciousdasher](../enemies/viciousdasher.md) |
| New flagellant | `IS_PARRIED` | behaviour timer 2 s | yes (pause continues) | [newflagellant](../enemies/newflagellant.md) |
| Old flagellant | `GotParry` | `ParryBehaviour` 1 s, `Alive` halves life | yes | [flagellantb](../enemies/flagellantb.md) |
| Shield maiden | `PARRY` | behaviour timer 0.6 s | **no** | [shieldmaiden](../enemies/shieldmaiden.md) |
| Acolyte | `GotParry` | `ParryBehaviour` 1 s, `Alive` halves life, restarts the tree | yes | [acolyte](../enemies/acolyte.md) |
| WheelCarrier | own code (1,358 lines) | `ParryBehaviour` 3.5 s | — | [wheelcarrier](../enemies/wheelcarrier.md) |

Not synced yet, parryable: FlyingPortrait, GhostKnight, LanceAngel ([../enemies/CANDIDATES.md](../enemies/CANDIDATES.md)).

## Decisions (user)

- **A stagger opens every copy.** A parry by any player lets every player's hits land during the stagger. The only time a copy refuses hits is the finishing move.
- **Owner set** instead of "the latest parrier owns": the host never resumes attacking while any player still sees the stagger.
- **Owner-only execution window** (replaces the vanilla rule online): while an enemy is executable, only the player who opened the window acts on it, with both vanilla choices on their copy (the finisher prompt, or a hit after 0.5 s for a quick kill). Every other copy ignores hits for the whole window, so a finisher and another player's killing hit never cross. Protection ends when the owner finishes or kills it, when the window runs out (vanilla recovery, half life), or when the owner leaves. Observers see the stun, then the finisher as the stripped clone, then the death.
- **No separate riposte experiment:** before porting an enemy, read what a riposte does to it in the decompiled code, note it on its page, and test against that note.
- **Order:** parry ports first, then the execution stage, then the WheelCarrier onto the core.

## Execution window (`EnemyExecutionSync.cs`)

**Status:** implemented, untested in game. **Off by default** (user, 25 December): `coopExecutions` in `Multiplayer.cfg`. With it off, a killing hit kills, as before.

- **The setting is per player:** it decides whether *your* hits open executions. A teammate's window is always mirrored, so mixed settings are safe.
- **Enemies:** the table in `EnemyExecutionSync.cs` (acolyte, both rollers, bishop, cross crawler, both flagellants, Menina, Nun, boomerang thrower, runner, shield maiden, vicious dasher, walking tomb). No handler code: a new enemy needs a row there, `DisableExecutionOnline`, and a handler whose `SetAuthority(false)` makes the copy inert. The WheelCarrier keeps its own code and ignores the setting.
- **All routes** (riposte, heavy finishing blow, lunge, charged attack, stun) go through the same path: the opening is read from `Enemy.IsStunt`, which the native `Execution` sets and `Alive` clears.

| Moment | Owner's copy | Everyone else's copy |
| --- | --- | --- |
| Opens | native; a guest reports its damage, then state 2 | AI off (`SetAuthority(false)`), enemy and its colliders off, stun loop of the stripped prefab (`ExecutionPresentation.cs`) |
| Finisher | native; `EnemyExecutionStarted` | the clone plays the clip, the executor's avatar is hidden, then the enemy object goes, as in vanilla |
| Quick kill (a hit after 0.5 s) | native | the enemy reappears and plays its normal death |
| Stun runs out | native `Alive`; a guest reports 0 | the host sets half base life (Nun: keeps it) and resumes the AI |
| Owner leaves the room | — | same as running out (host checks every 0.5 s) |

Rules in the code:

- **Damage of the opening hit:** `Enemy.Execution(hit)` deals it before any `EnemyDamageArea` sees the hit, so `EnemyNoExecutionOnlinePatch` captures that call. Its hit ID starts with `execution-opening:` and the host never lets it kill. (This answers the old open question; the WheelCarrier captures its whole `Damage`.)
- **While a window is open** the host refuses hits from anyone but its owners.
- **Two openers at the same moment** both own the window (owner set, like the parry). The first kill wins: the other's prompt goes away, unless they already started their own finisher, which plays out.
- **Followers** learn the window from snapshots: SpecialState `254`, reserved for every handler. No new message, no protocol bump.
- **The owner's hidden enemy has its animator off.** Vanilla culls it; `EnemySync` forces `AlwaysAnimate`, which would let `ParryBehaviour` call `Alive` under the prompt.
- **New authority:** the owner reports 2 again; mirrors of the old authority end.
- **No kill after a finisher** (its report was sent under an older authority): the host commits the death when the clip ends.

**Next:** test items E.1 to E.9 ([../TESTING.md](../TESTING.md)), then decide the default, then the WheelCarrier onto both cores.
