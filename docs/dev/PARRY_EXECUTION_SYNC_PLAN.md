# Parry and execution sync: plan for all enemies

Status: **step 0 done (generic report path; WheelCarrier regression A4 passed). Step 1 done on the vicious dasher (user's choice over the flagellant): the user sees no desync (checklist B9). Steps 2+ not started.** Pick this up when the next enemy that can be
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
