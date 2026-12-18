# Parry and execution sync: plan for all enemies

Status: **step 0 done (generic report path; WheelCarrier regression A4 passed). Step 1 done on the vicious dasher (user's choice over the flagellant): the user sees no desync (checklist B9); the legionary copies it (B19, awaiting test). Section 6 is the refactor plan for the parry core: decisions recorded (6.4), step 1 written (core plus the legionary), awaiting test. Execution stays deferred until that is clean.** Pick this up when the next enemy that can be
parried like the WheelCarrier needs a two-way parry, or when execution work starts.

Today only the WheelCarrier syncs parries and executions both ways. Every other synced enemy
that can be parried shows a guest's parry on the guest's screen only, and has execution turned
off online (see the per-enemy notes in [ENEMY_SYNC.md](ENEMY_SYNC.md)). This document says how to
generalise the WheelCarrier's model instead of copying its 1,200 lines per enemy.

Read first: the hard rules in [ENEMY_SYNC.md](ENEMY_SYNC.md#hard-rules) and
[investigations/WHEELCARRIER_EXECUTION_CHAIN.md](investigations/WHEELCARRIER_EXECUTION_CHAIN.md).
This plan follows them; where it seems to disagree, they win.

---

## 1. How the game does it (verified in the decompiled source)

### 1.1 Parry

- The player's `Parry` ability (`Gameplay.GameControllers.Penitent.Abilities/Parry.cs`) only
  parries hits that are not Heavy or Simple and not Fire, Toxic, Magic, Lightning or Contact.
  On success it calls the enemy's virtual `Enemy.Parry()` (through
  `PenitentSword.SuccessParryChance`).
- Regular enemies that override `Parry()`: **Acolyte, Flagellant (old), NewFlagellant,
  FlyingPortrait, GhostKnight, LanceAngel, Legionary, ShieldMaiden, ViciousDasher,
  WheelCarrier.** Some bosses override it too; they are out of scope.
- The enemy staggers (usually `GotParry = true` plus an `IS_PARRIED`/`PARRY` animator state).
  Each enemy recovers on its own clock: for example `ParryBehaviour` calls `Alive()` after 1 s,
  the flagellant's `maxParryTime` is 2 s and the shield maiden's 0.6 s.
- The player being pushed back is the player's own animation. It is already local and needs no
  sync.

### 1.2 From parry to execution

`Enemy.Execution(Hit)` (`Gameplay.GameControllers.Entities/Enemy.cs:162`) decides whether a hit
opens an execution. It returns false at once if `IsExecutable` is off (the Legionary, Isabel
and LionHead, for example). Otherwise any one of these routes opens one:

| Route | Condition read by the game |
| --- | --- |
| Riposte | `Core.Logic.Penitent.ActiveRiposte.IsTriggeredRiposte`: the player attacked inside the riposte window after a parry |
| Heavy finishing blow | a Heavy hit that would kill, and `Core.Logic.ExecutionController.CurrentEnemyCanBeExecuted` (a per-player count of killed executable enemies against a random tier from the player's combo upgrades) |
| Lunge or charged attack | a Heavy hit while `LungeAttack.Casting` or `ReleaseChargedAttack`, and the enemy `IsAttacking` |
| Stun hits | `DamageType.Stunt`, or `OptionalStunt` when it would not kill |

When it opens one, `Execution(hit)` also **deals damage** (down to 1 life at least) before the
enemy's `GetStun` spawns its execution prefab (`EntityExecution`). The prefab stays for
`Enemy.StuntTime` (5 s), then the enemy recovers with half of its base life. Pressing the
interact button on the prefab runs the finishing move, which kills the enemy.

**The window can be hit (verified, `Tools.Level.Interactables/Execution.cs`).** The enemy itself
is moved to the `Default` layer and hidden (e.g. `WheelCarrierBehaviour.Execution`), but the
execution prefab is `IDamageable` with its own `EnemyDamageArea`: after `SafeTimeThreshold`
(0.5 s in the WheelCarrier and Acolyte prefabs) any hit kills the enemy at once (`Death` clip,
`KillEntity`), with no finishing move. Hits are ignored only while the player is in the finishing
move (`Penitent.IsOnExecution`, read from the **local** player).

**Key consequence:** every route reads the **local** player (`Core.Logic.Penitent`, the local
`ExecutionController`). So whether a hit opens an execution can only be decided on the client of
the player who landed it. A host judging a relayed hit would read its own player and get it
wrong.

### 1.3 Testing aid

The vanilla console command `execution` sets `Enemy.DebugExecutionActive`, which makes
`Execution(hit)` return true for any hit (`Gameplay.UI.Console/ExecutionCommand.cs`). It lets the
heavy, lunge and stun routes' shared path be tested without a late-game save.

The mod's `dbg execution` command wraps both test aids for any enemy, debug-spawned or authored:
`heavy` keeps the kill counter ready (the real killing-blow route, without the luck), `any` is
the developer switch above.

---

## 2. What the WheelCarrier already proves

These parts exist and are user-validated for the WheelCarrier. The plan reuses them.

- **Owner model.** The player who parried *owns* the episode. Only the owner runs the native
  `Parry`, `Execution` and `Alive`. Everyone else, the host included, **mirrors** it as
  presentation only.
- **Report channel.** `NetworkType.EnemyStateReport` (24): a guest reports its local transition
  (0 alive, 1 parried, 2 executable). The server routes it to the scene host. The host checks it
  against scene, epoch, generation and revision, mirrors it, and shares it.
- **No timers on mirrors.** A mirror never recovers by its own clock. Native recovery is
  suppressed on mirrors (`WheelCarrierRemoteParryRecoveryPatch`), and the episode ends only when
  the owner reports state 0. Owner disconnect, authority change and scene change drop the mirror.
  A timeout-based auto-recovery is forbidden by the hard rules.
- **Execution presentation.** `NetworkType.EnemyExecutionStarted` (25) plus a stripped clone of
  the execution prefab on observers. The death stays the authoritative commit, through the
  normal death path.

What tied these to the WheelCarrier before step 0 (kept for history; the first two and the
server's log text are generic now, see section 4 step 0):

- `EnemyDeathSyncManager.ReportWheelCarrierStateChange` and
  `ApplyRemoteWheelCarrierStateReport` take or require a `WheelCarrier`
  (`resolved is WheelCarrier`).
- Client and server validation hard-code `state > 2`. The server's log text names the
  WheelCarrier.
- The mirror logic (hold, suppress recovery, death cleanup) lives in
  `WheelCarrierEnemySyncHandler`.

---

## 3. Target design

### 3.1 States

One small enemy-agnostic state set, reported by the owner:

| Value | Meaning | Ends when |
| --- | --- | --- |
| 0 Normal | no episode | — |
| 1 Parried | staggered by the owner's parry | the owner reports 0 (its native recovery ran) or 2 |
| 2 Executable | the owner opened an execution | the owner reports 0 (its `StuntTime` ran out), or the enemy dies |

These match the WheelCarrier's existing 0/1/2, so the WheelCarrier can move over unchanged
(step 5).

### 3.2 Generic layer

- **Report path.** Keep `EnemyStateReport` and its revision rules. Make the host-side dispatch
  generic: resolve the enemy, find its `EnemySyncHandler`, and call a virtual. Handlers that do
  not opt in reject the report, as today.
- **Handler surface** (names are placeholders):
  - `bool SupportsCombatStateSync`: off by default.
  - `MirrorRemoteParry(owner, orientation)`, `MirrorRemoteExecutable(owner, orientation)`,
    `EndRemoteEpisode()`: presentation only, never the native methods.
  - `bool SuppressNativeRecovery`: true while mirroring; used by each enemy's recovery patch.
- **Owner-side hooks.** A postfix on each enemy's own `Parry()` override reports 1. A postfix on
  its `GetStun`/`Execution` path reports 2. A postfix on `Alive()` reports 0. Patch the concrete
  overrides rather than `Enemy.Parry`: most overrides call `base.Parry()` first, so a base
  postfix would fire before the override has set its state.
- **AI freeze on the host.** While the host mirrors a guest's parry, its AI must not act.
  Usually the enemy's own `GotParry` flag does that (the WheelCarrier's `Update` already checks
  it). Check this per enemy.

### 3.3 Rules carried over

- Never call native `Parry`, `Execution` or `Alive` on a non-owner.
- No timer-based recovery on mirrors. Owner disconnect, authority change and scene change end
  the mirror.
- The execution decision is made only on the hitter's client (section 1.2).
- `Execution(hit)` already deals damage on the owner. It must not also be applied through the
  normal hit or damage report. Verify how the WheelCarrier avoids the double count before
  reusing it.
- **Decided (user): only the owner may finish an execution.** The player who made the enemy
  executable owns that execution alone; other players get no prompt and cannot use it. They still
  see it played out on their screen: the executable stun while it lasts, then the finishing move
  as the stripped execution clone (the WheelCarrier's observer path, section 2), then the death.

---

## 4. Steps

**Order decided by the user (after step 1):** first get every enemy synced. Then run a parry-to-riposte experiment on each enemy that can be riposted, to see its reaction in game. Then refactor (the generic mirror code), using what the experiments show. Steps 2+ below follow that experiment.

Each step ships and is tested on its own before the next.

0. **Generalise the report path, no behaviour change.** Dispatch through the handler, generic
   validation and log text, protocol version bump if the payload changes. Test: the WheelCarrier
   parry and riposte execution still work exactly as before (host and guest as owner).
   **Written, awaiting test (checklist A4):**
   - `EnemySyncHandler`: `SupportsCombatStateSync` (off by default), `CombatState`,
     `ApplyRemoteCombatState(state, orientation, owner)` and the constants 0/1/2. The
     WheelCarrier handler opts in: its `SpecialState` is the combat state, and
     `ApplyRemoteCombatState` forwards to its existing `ApplyRemoteSpecialState(..., false)`.
   - `EnemyDeathSyncManager.ReportCombatStateChange(Enemy, ...)` and
     `ApplyRemoteCombatStateReport` replace the WheelCarrier-only pair, with the same checks in
     the same order. The host resolves any enemy and rejects it unless its handler opts in.
   - The payload is unchanged (`EnemyStateReport` 24), so there is no protocol bump. Server
     and client log text are generic: `[CombatStateSync]`, and `[CombatStateDiag]` behind
     `EnemyDiagnostics.EnableCombatStateDiagnostics`.
   - Still WheelCarrier-only, on purpose: the execution message (`EnemyExecutionStarted`, step 3)
     and the mirror logic inside its handler (step 5).
1. **Two-way parry on one enemy.** Done first on the **vicious dasher** (user's choice): see its ENEMY_SYNC.md entry. Its AI freezes on `GotParry` by itself, and its recovery timer is the Parry state's `ParryBehaviour`, skipped on the mirror. The original suggestion was the flagellant (`NewFlagellant`). It already has a local
   parry hook (`NewFlagellantFollowerParryPatch`) and a parried `SpecialState` (6). Test: a guest
   parry staggers the enemy for the host too and recovers when the guest's copy recovers; the
   host's AI does not attack during it; disconnect during a stagger clears it.
2. **Roll out two-way parry** to the other synced enemies that can be parried: ViciousDasher,
   ShieldMaiden, Acolyte. Then Legionary, GhostKnight, LanceAngel and FlyingPortrait as they get
   synced. One enemy per commit.
3. **Execution from riposte, one enemy first** (flagellant). The owner reports 2. Observers show
   the stripped execution clone, generalised from the WheelCarrier's. The finishing move goes
   through `EnemyExecutionStarted` and the normal death. Remove that enemy's
   `DisableExecutionOnline`. Then roll out per enemy.
4. **Heavy finishing blow, lunge, charged and stun routes.** Same report and presentation; only
   the trigger differs. Test with the `execution` console command (section 1.3) where a save
   lacks the upgrades.
5. **Move the WheelCarrier onto the generic layer.** Last, because it is the one validated
   implementation. Its regression test is the existing WheelCarrier checklist.

## 5. Open questions

- Per enemy: which flag freezes its AI during a mirrored parry, and where its native recovery
  timer lives (a `ParryBehaviour`-style animator state or a handler or behaviour timer).
- How the riposte damage from `Execution(hit)` reaches the host today for the WheelCarrier, and
  whether it is reusable unchanged.
- Bosses that can be parried are out of scope until boss sync exists.

---

## 6. Refactor plan: a shared parry core (step 1 written, awaiting test)

Scope decided by the user: parry, riposte and the opening of the execution window move to shared
code. The execution itself (finishing move, observers' clone) waits until that is clean; the
WheelCarrier is the only enemy with it and still has the one-frame blink.

### 6.1 Inventory (decompiled code and the private prefab export)

| Enemy | Parry sync today | Freezes the AI | Native recovery | Executable (online: off) |
| --- | --- | --- | --- | --- |
| WheelCarrier | two-way, own 1,358-line handler | `GotParry` (its `Update`) | `ParryBehaviour`, 3.5 s | yes, synced (blink bug) |
| ViciousDasher | two-way (B9 passed) | `GotParry` (state machine pause) | `ParryBehaviour`, 10 s; `Alive` rewrites life to half base | yes |
| Legionary | two-way (B19 pending) | `GotParry` (AttackState) | `ParryBehaviour`, 0.75 s; also opens `CanTakeDamage` | no (`IsExecutable` off) |
| NewFlagellant | follower presentation only (SpecialState 6) | `_parryRecoverTime` (no `GotParry` on parry; see 6.5) | behaviour timer `maxParryTime` → `IS_PARRIED` off, Idle | yes |
| Flagellant (old) | local only | `GotParry`, tree | `ParryBehaviour`, 1 s; `Alive` replays Idle | yes |
| ShieldMaiden | follower presentation only (handler runs the timer) | `_parryTime` (attack lapse) | behaviour timer → `ParryRecover` (no `GotParry`) | yes |
| Acolyte | local only (ParryReaction left on the next replay) | `StopBehaviour()` (tree stopped) | `ParryBehaviour`, 1 s → `Alive`: restarts the tree, **life to half base** | yes |

Not synced yet, out of scope: FlyingPortrait, GhostKnight, LanceAngel, bosses.

What this shows: the *episode* logic (who owns it, reports, mirror bookkeeping, ending it) is the
same everywhere and is already written twice (dasher, legionary). The *presentation* (which flag
freezes the AI, which state staggers, how it recovers, what `Alive` breaks) is per enemy and small.

### 6.2 Design

**`EnemyParrySync` (new, composition like `EnemyShotTracker`/`EnemyRemotePerception`).** One per
handler, owns the episode:

- owner side: `ownsLocalParry`; reports 1 on the native parry and 0 when it ends;
- host side: `mirroredOwner`, begin/end, the throttled owner-left check, ends on authority loss
  and death; never a timer (hard rule);
- `CombatState`, `SupportsCombatStateSync`, `ApplyRemoteCombatState` forward to it;
- `SuppressNativeRecovery` (host while mirroring);
- `OnAuthoritativeHit()`: a hit on a mirrored stagger ends it the vanilla way (the riposte).

**Episode end by polling, not by patching every `Damage` and `Alive`.** Owner side: in
`OnSyncUpdate`, if it owns a parry and the adapter says the copy is no longer parried, report 0
(riposte, recovery and any other vanilla exit, one path). Host side already works this way (the
dasher's `TickParryMirror`). One bool per frame per parried enemy.

**Adapter (per enemy, small).** An abstract class the handler implements in a few lines:

- `bool IsParried` — the enemy's own flag (`GotParry`, the `IS_PARRIED` / `PARRY` bools for the new flagellant and the shield maiden, ...; see 6.5);
- `void MirrorBegin()` / `void MirrorEnd(bool restore)` — presentation only: freeze flag, stagger
  state, open to hits; restore = what `Alive` would do, minus its side effects;
- `void ApplyRiposteHit()` — what the enemy's own `Damage` does to a parried copy (e.g. the
  legionary closes `CanTakeDamage`), run by the authority's damage reaction;
- optional `OnFollowerParryPhase(bool)` — a parry seen in the authority's SpecialState (the
  enemy's phase encoding stays in the handler).

**Generic patches (one file, `EnemyParryPatches.cs`).**

- *Parry report:* one postfix with `TargetMethods()` over the concrete `Parry()` overrides from a
  table (section 3.2: patch overrides, not `Enemy.Parry`).
- *Recovery suppression:* one prefix on `ParryBehaviour.OnStateUpdate` (WheelCarrier, dasher,
  legionary, both flagellant/acolyte controllers). Behaviour-timer enemies (NewFlagellant,
  ShieldMaiden) keep a small enemy-specific patch.
- *Follower `Alive` guard:* `Alive` overrides that rewrite life (dasher, acolyte) keep the life on
  a follower (the dasher's `ViciousDasherAlivePatch`, generalised by the same table).

**Owner set (decided).** The host keeps every player in the current parry, not only the latest:
a second parrier joins, each report of 0 removes only its sender, a player who leaves is removed,
and the mirror ends when the set is empty. The host then never resumes attacking while any
player still sees the stagger. A hit still ends the stagger at once (vanilla). Execution stays
single-owner (section 3.3).

**Riposte.** Vanilla routes a riposte through `Enemy.Execution(hit)` on executable enemies; online
`DisableExecutionOnline` makes it a plain hit, which the normal damage report carries. So in this
stage a riposte is "a hit on a parried copy": damage report, host `OnAuthoritativeHit`, the
owner's poll reports 0. No new message.

**Opening the execution window (state 2), designed now, switched on later.** The core already
carries state 2: the owner's `GetStun`/`Execution` hook reports it, the adapter gets
`MirrorExecutable()`/`EndExecutable()`, and the mirror ends on the owner's 0 or the death. It stays
off (`DisableExecutionOnline`) per enemy until the execution stage, which reuses
`EnemyExecutionStarted` and the WheelCarrier's observer clone.

### 6.3 Steps (one commit and one test each)

1. **Core plus patches, port the legionary** (smallest, `ParryBehaviour`, not executable). Its
   B19 result is the baseline: behaviour must not change. **Written, awaiting test:**
   `EnemyParrySync.cs` holds `IEnemyParryPresentation`, the core, `EnemyParryReportPatch` (one
   postfix over a table of `Parry()` overrides; the legionary only for now) and
   `EnemyParryRecoveryPatch` (`ParryBehaviour.OnStateUpdate`: skipped while the host mirrors, and
   on a corpse). `EnemySyncHandler` routes `SupportsCombatStateSync`, `CombatState` and
   `ApplyRemoteCombatState` to `ParrySync` by default; the WheelCarrier and the dasher still
   override them. The legionary's own parry patches (report, riposte end, `Alive`) are gone: the
   owner's end is polled. Riposte (code read): the legionary is not executable, so a riposte is a
   hit on the parried copy; `Legionary.Damage` closes `CanTakeDamage` and clears `GotParry`, which
   the host's `ApplyParriedHit` repeats for a reported hit. The owner set's multi-guest path needs
   a third player to test.
2. **Port the dasher.** Written (`fb505d5`): the dasher is an `IEnemyParryPresentation`; its mirror, owner and report code are gone; kept: the local 1 s pause after its own riposte (the `Damage` hook, which no longer reports) and the follower life guard on `Alive`. Awaiting test: B9 regression.
3. **New two-way parry:** NewFlagellant (written, `a1ff0e4`; awaiting test B21), then Flagellant (old; written, `b928dbe`; awaiting test B22), then ShieldMaiden (`3f85819`; passed B23), then Acolyte (written, `8413bd0`; awaiting test B24)
   (the tree restart and the life rewrite in `Alive` make it the riskiest). Each replaces that
   handler's one-way parry code.
4. **Execution window (state 2)** on one executable enemy, with the execution stage.
5. **WheelCarrier onto the core**, last (step 5 of section 4).

### 6.4 Decisions (user)

- **A stagger opens every copy.** A parry by any player, the host included, lets every player's
  hits land during the stagger (health does not matter: enemies will be scaled to the player
  count later). The only time a copy refuses hits is the **finishing move** of an execution, not
  the executable window, so two players cannot both finish it. This is vanilla (section 1.2): a
  hit on the execution prefab after 0.5 s kills the enemy without the finisher.
- **Owner-only execution window (decided, replaces the vanilla rule above for online play).**
  While an enemy is executable, only the player who opened the window acts on it: they keep both
  vanilla choices on their own copy (the prompt for the finishing move, or a hit after 0.5 s for a
  quick kill). Every other copy ignores hits for the whole window, so a finisher and someone
  else's killing hit can never cross on the network. The protection ends with the window: the
  owner finishes or kills it, the window runs out (vanilla recovery, half of base life), or the
  owner leaves the session. Built on state 2 of the core in the execution stage.
- **Owner set** instead of "the latest owns" (6.2): the safest against a desync.
- **The riposte experiment is folded into each port:** before porting an enemy, read what a
  riposte does to it in the decompiled code and note it in step 1/3's entry; its test gets
  riposte items against that note. No separate pass.

### 6.5 Port notes per enemy (code read before porting; decision 3 of 6.4)

Read from the decompiled code and the prefab export. "Riposte" is online behaviour: execution is
off, so a riposte is a plain hit on the parried copy. Common to all: an `Alive()` that rewrites
life to half of base also runs on a follower's own copy after its own unriposted parry; the next
snapshot (every 0.08 s, health included) puts the host's life back, so it is harmless.

**Vicious dasher (step 2).** Parry: `ViciousDasherBehaviour.Parry` sets `GotParry`, clears
`IsAttacking`, `IS_PARRIED` on (the Parry state leaves on `!IS_PARRIED`). AI: pauses while
`GotParry` or the private `_parryRecoverTime > 0`. Recovery: `ParryBehaviour` on the Parry
state, **10 s** → `Alive` (layer, sprite, `IS_PARRIED` off, Idle, life to half base). Riposte:
`Damage` (ignored while its lunge lerps) takes the damage, clears `GotParry`, `ResetParryRecover`
(a 1 s pause), `IS_PARRIED` off, flash. Presentation: `IsParried` = `GotParry`; begin/end are the
handler's current `BeginParryMirror`/`EndParryMirror` bodies; `ApplyParriedHit` = clear
`GotParry`, `ResetParryRecover`, `IS_PARRIED` off. `OnOwnedParryEnded` must start the local
recover pause (`0a9d06f`) only after a riposte, not after the recovery: tell them apart by the
private `_parryRecoverTime` (1 after a riposte, 0 after `Alive`) or keep the riposte hook. Keep
`ViciousDasherAlivePatch`'s follower life guard; its suppression half is replaced by the core's
recovery patch. Regression: B9.

**New flagellant.** Parry: `NewFlagellantBehaviour.Parry` clears `IsAttacking`, `IS_PARRIED` on,
private `_parryRecoverTime = maxParryTime` (2 s in the prefab). It does **not** set `GotParry`
(only its `Execution` does). AI: pauses (Death state) while `GotParry` or `_parryRecoverTime > 0`.
Recovery: a behaviour timer (private `CheckParryCounter`) → `IS_PARRIED` off, Idle state; no
`ParryBehaviour` on its ParryReaction state. Riposte: damage, `Behaviour.Damage` → Hurt
(`flinchDuringAttacks` on), `IS_PARRIED` off; the 2 s timer keeps counting, so the AI pause
outlasts the pose. Presentation: `IsParried` = the `IS_PARRIED` bool (the timer is private). The
mirror holds the AI by setting `_parryRecoverTime` (reflection) and needs its own suppression
patch on `CheckParryCounter` while mirroring (the core's covers only `ParryBehaviour`).
`ApplyParriedHit`: `IS_PARRIED` off and the vanilla pause left (`ResetParryRecover`). Replaces the
handler's follower timer (`_localParryRemaining`).

**Old flagellant.** Parry: `GotParry` on, ParryReaction clip. Recovery: `ParryBehaviour` on
ParryReaction, **1 s** → `Alive` (layer, sprite, Idle, life to half base, `StartBehaviour`).
**Correction:** the handler's comment says ParryReaction has no exit; it does, through this
`Alive`. AI: nothing holds it in vanilla (the tree keeps running during the 1 s pose; the
controller's ParryReaction has no transitions, only Any State HURT/OVERTHROW). `Alive` leaves
`GotParry` on (only `Damage` clears it). **Port (`b928dbe`):** the mirror stops the tree and
restarts it when it ends; an `Alive` postfix clears `GotParry` online (so the core sees the
recovery) and keeps the authority's health on followers; a guest's own stagger ignores the
authority's movement and attack replays while it lasts. Riposte: `Damage` takes the damage, `DamageImpact` when
`canBeStunLocked`, clears `GotParry`. Presentation: `IsParried` = `GotParry`.

**Shield maiden.** Parry: `OnParry` resets the attack lapse, `PARRY` bool on, private
`_parryTime = maxParryTime` (**0.6 s** in the prefab). No `GotParry`. AI: `Attack()` refuses while
`IsBeingParried()` (`_parryTime > 0`); movement during it to check. Recovery: a behaviour timer in
its update → `ParryRecover` (`PARRY` off) → parryReactionToIdle → Idle. Riposte: `Damage` checks
`GuardHit` first (check whether a front riposte is guarded), else damage and flash; a hit does not
end the stagger, the timer does. Presentation: `IsParried` = the `PARRY` bool; the mirror sets
`_parryTime` by reflection and suppresses that timer while mirroring. **Port (`3f85819`):** as
planned, except that the handler's follower timer is kept (the behaviour is off on followers) and
now always clears `PARRY` at its end. `ApplyParriedHit` returns false, so a riposte (guest's or
host's) leaves both the mirror and the guest's own stagger to the timer, as in vanilla.

**Acolyte (last, riskiest).** Parry: `Acolyte.Parry` sets `GotParry`, stops its lerp;
`AcolyteBehaviour.Parry` plays ParryReaction, shakes the camera, `Animator.speed = 1.75`,
**stops the tree**, and starts `AdjustParryDistance`, a lerp toward the **local** Penitent (a
mirror must not run it). Recovery: `ParryBehaviour` on ParryReaction, **1 s** → `Alive` (layer,
sprite, speed 1, Idle, life to half base, `StartBehaviour`). **Correction:** as for the old
flagellant, ParryReaction does exit through this `Alive`. Riposte: `Damage` (outside its Attack
state) takes the damage, flashes, plays Damage; then `GotParry` off and `StartBehaviour`.
Presentation: `IsParried` = `GotParry`; the mirror stops and restarts the tree itself and sets the
animator speed; followers keep `BlockFollowerBehaviourStart`.

**Core fixes from review (`4e84c47`).** `EnemySyncHandler.Attach` no longer re-runs `OnAttach` for
the same enemy (each guest report re-attached and reset the core). Native recovery runs only on
the copy whose player owns the stagger (`SuppressNativeRecovery`). Host owners are dropped when
they leave the room. A guest's own stagger ends when the authority's hit cue arrives
(`OnRemoteHit`, presentation only), and `OnOwnedParryEnded(byAuthority)` then takes the
authority's latest state. `OwnsLocalParry` is exposed for ports whose stagger is not `GotParry`.
`ApplyParriedHit` now reports whether a hit ends the stagger (`3f85819`, shield maiden port);
the core ends a mirror or a guest's own stagger on a hit only when it does. Left for its stage:
moving `WheelCarrierVisualProbe.DescribeClip` to a neutral helper (execution stage).
