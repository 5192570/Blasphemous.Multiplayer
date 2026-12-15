# Enemy sync

How enemies are shared between players, what has been validated, what is still open, and the rules learned the hard way.

## Model

- **Scene host authority.** Per scene, one client is the authority (server `SceneAuthorityManager`). It runs native AI and publishes snapshots; other clients show a puppet.
- **Per spawned instance.** Each enemy is identified by its authored scene spawn point (`SpawningId` plus position). Generation/revision numbers in `EnemyDeathSyncManager` keep death/respawn consistent.
- **Opt-in by type.** `EnemySyncManager.HandlerTypes` is the only gate. A row maps an enemy class to a thin adapter (`EnemySyncHandler`). Unsupported enemies are left fully native.
- Protocol version: **16**.

Keep this model. Avoid a broad sync redesign, speculative tier hierarchies or capability registries without a demonstrated need.

## Components

| File | Role |
| --- | --- |
| `EnemySyncManager.cs` | Registration table; attaches handler + `EnemySync` on `Entity.Started`. |
| `EnemySync.cs` | Generic authority, identity, snapshots/interpolation, target selection, animator culling policy. |
| `EnemySyncHandler.cs` | Adapter contract: authority on/off, snapshot, hit reaction, death hooks, optional attack replay (`ApplyRemoteAttack`). |
| `FoolEnemySyncHandler.cs`, `WheelCarrierEnemySyncHandler.cs`, `WaxCrawlerEnemySyncHandler.cs`, `StonersEnemySyncHandler.cs`, `CrossCrawlerEnemySyncHandler.cs`, `AcolyteEnemySyncHandler.cs`, `JumperEnemySyncHandler.cs`, `WalkingTombEnemySyncHandler.cs`, `RunnerEnemySyncHandler.cs`, `ReekEnemySyncHandler.cs`, `NunEnemySyncHandler.cs`, `ShieldMaidenEnemySyncHandler.cs`, `BishopEnemySyncHandler.cs` | Enemy-specific translation and presentation. |
| `EnemySyncGuards.cs` | Shared opt-in guards: no execution online, no follower tree restart, puppet-aware `VisionCone`, `CheckTrigger2D` sensor bridge. |
| `EnemySyncSharedPatches.cs` | Shared helpers for handlers: `EnemyAttackRelay` (native attack hook → EnemyAttack packet on the authority) and `EnemyLiveChaseTargetPatch` (trees that cache their first target chase the live one online). |
| `EnemyRemotePerception.cs` | Lets authority-side sensors "see/hear" remote players' puppets; sensor-list mirroring and cleanup. |
| `EnemyDeathSyncManager.cs` | Spawn identity, generation/revision, damage/death transport. Change lifecycle code here cautiously. |
| `EnemyDiagnostics.cs` | On/off switches for enemy-specific diagnostics (all off by default). |
| `EnemyHpDebugDisplay.cs` | HP labels over enemies. **On by default and should stay on.** |

## Adding a synced enemy

1. Write a thin adapter for its authority/walk/hit verbs.
2. Verify its death presentation; death *transport* is generic, but *presentation* stays per adapter and is never generalised.
3. Add one row to `HandlerTypes`. A row enables tracking, HP, damage **and** death transport together. If a movement/HP-only stage is wanted, first propose an explicit gate change.
4. Test representative prefab variants; do not mass-register by class name. T4 bosses and scripted enemies are out of scope.

Before wiring, classify the candidate: enemy/behaviour classes, movement mechanism (`NPCInputs`, transform, physics/path), animator, sensors/behaviour tree, damage/death hooks, prefab/scene dependencies. Separate evidence from hypotheses.

## Validated behaviour (user-tested)

- **Fool, WheelCarrier, WaxCrawler** sync in both scene-host directions: movement, HP, attacks, death.
- **MudCrawler** (prefab variant on the `WaxCrawler` class): P1/P2 emergence, repeated cycles, submerging with P1 watching or away. P2 *damaging* it has not been tested. `MudCrawler`, `WaxCrawler` and `SewerCrawler` share the `WaxCrawlerBT` graph; that alone does not prove every variant works.
- **Remote perception:** WaxCrawlers react to follower players via `EnemyRemotePerception`; the Wax wake policy still calls `Rise()` in its adapter. WheelCarrier keeps its separate vision patch.
- **Performance:** unchanged snapshots fall back to a heartbeat; spawn identities are cached; no noticeable follower slowdown.
- **Offscreen freeze fix:** prefab Animators used `CullCompletely`, freezing authority AI offscreen. `EnemySync` forces registered enemies' main Animator to `AlwaysAnimate`. Offscreen animation cost is unmeasured, not a known regression.
- **WheelCarrier finisher side:** observer clone uses vanilla `Execution.FlipAnimation` with the owner's side (`6b48648`). Presentation only.
- **Quiet diagnostics:** enemy-specific diagnostics default off without loss of function.

## Implemented, not yet tested

- **Stone thrower (`Stoners`, EN05).** User-validated in multiplayer, including remote perception (a guest alone wakes it and draws throws). Host runs the vanilla tree; followers mirror Buried/Raised, throws (EnemyAttack → native `ATTACK`), facing, hurt and death. Its graph's `IsRaised`/`IsVisible` are bound to `StonerBehaviour` properties, so the handler wakes it like the raise branch (`IsRaised = true`, `Raise`) when a puppet is in the hearing sensor, and throws at a puppet in the vision sensor on the tree's 2–5 s cadence only while the host's Penitent is not in that sensor.
- **Cross crawler (`CrossCrawler`, EN13).** User-validated in multiplayer, including chasing the guest. The first test showed it walking only to the host: the tree's `GetTarget` node is under a once-only `Filter`, so its `target` variable kept the host; `Chase` now uses the live `Entity.Target`. Fool-shaped: host runs the tree (`GetTarget → CanSeeTarget → Chase/Attack/Idle`), followers walk/stop from snapshots, turn with the vanilla `LookAtTarget`, replay attacks, blink on hits, play `Behaviour.Death()`. `CanSeeTarget` accepts a puppet target with the same distance/angle test and a clear line (vanilla needs a `Penitent`-layer hit). **Execution is disabled while connected** (a killing heavy hit kills); offline unchanged.
- **Acolyte (`Acolyte`, EN02/EV02 — `acolyte`, `acolyteb`).** User-validated in multiplayer (both variants). Fool-shaped: host runs the tree; followers keep it stopped, walk/idle from snapshots, replay attacks (`ATTACK` bool; the attack window hits the follower's local Penitent), hurt trigger + flash on hits (`SyncHitOnDamage`), vanilla death. Remote perception: the tree senses players with NodeCanvas `CheckTrigger2D` (TriggerStay, tag Penitent) on its visual/hearing sensors and saves the toucher into `penitentTransform` (= `AcolyteBehaviour.Target`); those sensors are registered with `RemoteTriggerSensorBridge`, which on the authority also reports a puppet inside them (preferring the committed player). `VisionCone.CanSeeTarget` accepts puppets (`VisionConeRemotePlayerPatch`, generic), and `CanSeeTarget` also tests the tree's own target when it differs from `Enemy.Target`. **Execution disabled online.** A follower's tree cannot be restarted by vanilla (`EnemyFollowerBehaviourStartGuard`: Damage after a parry, EnablePhysics). A parry on a follower is local presentation only; the next replayed attack or movement clears `ParryReaction`.
- **Jumper (`Jumper`, EN22/EV24 — `jumper`, `jumperb`).** User-validated in multiplayer (both variants). The follower used to hang at the jump peak until about a second after the host's copy landed. Cause, from the `[JumperDiag]` logs: the snapshot's `specialState` byte was capped at 0–2 in the client sender, the client receiver and the server relay, so every snapshot sent during JumpMax/JumpDescending/Landing (phases 3–5) was silently dropped and the follower held the last position (the peak) until Idle/JumpReady resumed the stream. Fixed in protocol 17: the cap is `Protocol.MAX_ENEMY_SPECIAL_STATE` (7), shared by all three checks; the retest confirmed it. `[JumperDiag]` (EnemyDiagnostics.EnableJumperDiagnostics) is off again. No tree: it jumps at `Enemy.Target` (the committed nearest player), so remote players trigger jumps on the host without perception patches. Followers disable the controller and `JumperAnimator` (both physics-driven), take position from snapshots and get the jump phase (Idle/Ready/Ascending/Max/Descending/Landing) as `SpecialState`, played with `Animator.Play`. The follower's `IsGrounded` follows the phase so its airborne attack area hits its local Penitent.
- **Walking tomb (`WalkingTomb`, EV21 — `walkingtomb`).** Syncs (user); first test found the guest could damage it from behind, fixed, awaiting retest. No tree: a `StateMachine` with Walk (patrol, turn at walls/ledges) and Attack (target in front, in the vision cone and within `MinAttackDistance`; the animator `ATTACK` bool is held while that holds). `Enemy.Target` is the committed nearest player and `VisionConeRemotePlayerPatch` lets the cone see puppets, so remote players trigger attacks on the host with no new perception patch. Followers disable the behaviour and the state machine (`WalkingTomb.OnPlayerSpawn` re-enables the behaviour, so a postfix re-applies the role), take position and facing from snapshots, and mirror the host's `ATTACK` bool as `SpecialState`; the follower's own clip fires `AnimationEvent_Attack`, whose weapon hits its local Penitent. The front guard resolves on the attacker's copy (a guarded hit changes no life, so nothing is reported), so every copy must guard: vanilla sets `IsGuarding` only in `WalkingTombBehaviour.OnStart`, which a follower never runs, so the handler sets it on attach. Flash on hits, `DEATH` played once. **Execution disabled online.**
- **Runner (`Runner`, EN33 — `runner`).** Implemented, untested. No tree: `RunnerBehaviour.OnUpdate` switches a `StateMachine` between Idle and Chase when the vision cone sees `Enemy.Target` (puppets via `VisionConeRemotePlayerPatch`). Chase sets the `RUN` bool, heavy contact damage at full strength and runs; a target behind plays the turn-around (`TURN_AROUND`/`TURNING`, the clip flips the facing mid-way), which ends in a random 30% scream. Contact damage is its only attack (`RunnerAttack`, subscribed in its own `OnStart`, so it works on followers). Followers disable the behaviour and the state machine, take position from snapshots, and mirror `SpecialState` (0 idle, 1 running, 2 screaming, 3 turning): running sets `RUN` and heavy contact damage, so the follower hits its local Penitent as hard as the host's copy would; a scream calls the vanilla `Scream` (frenzy below half life, from the synced life); a turn plays the vanilla turn-around, and snapshot facing waits while `TURNING` holds. The turn-around's random scream is skipped on followers (the host's roll arrives as `SpecialState`). `RunnerBehaviour.Runner` is set only in `OnStart` and the scream/turn clip callbacks use it, so the handler sets it on attach. Known loss: vanilla screams when its contact damage lands, but the host's copy never touches a puppet, so a guest being run over does not trigger a scream on the host. Flash on hits, `DEATH` played once. **Execution disabled online.**
- **Reek (`ExplodingEnemy`, EN08 — `reek`).** Implemented, untested. Fool-shaped: the host runs the tree (`ExplodingEnemyBehaviour.OnUpdate` starts it when `Enemy.Target`, the committed nearest player, is within `ActivationDistance`; `TargetCanBeVisible` uses the vision cone, which sees puppets). Contact damage comes from its `AttackArea`, which works on every copy, so a follower's touch hits its local Penitent. Followers keep the tree stopped and the behaviour disabled, walk/stop from snapshots, and turn like vanilla `LookAtTarget` (set facing without flipping the sprite, play `TURN`; the clip's exit flips it). Hits play `HURT` (`SyncHitOnDamage`; it never enters `EntityStates.Hurt`). Death is an explosion, not a corpse: `CHARGE_EXPLOSION`, then the Explode clip fires a heavy full-strength area attack and its exit destroys the object. Every copy plays it once, and puppets have no collider, so each blast hits only its local Penitent. `ExplodingEnemyBehaviour.ExplodingEnemy` is set only in `OnStart` and `Damage`/`StopMovement` use it, so the handler sets it on attach. Vanilla despawns a reek after 2 s off the local camera (`VANISH`, then destroy); online that is skipped for synced reeks (`ReekOnlineVanishPatch`), since the host's camera is not the guest's. Summoned reeks (ReekLeader pool) have no sync identity and stay vanilla. No execution.
- **Nun (`Nun`, EN12 — `nun`).** Implemented, untested. Cross-crawler shape: the host runs the tree (`NunBehaviour.OnUpdate` starts it once when `Enemy.Target` is within `ActivationDistance`), followers disable the behaviour, walk/stop and turn from snapshots (vanilla turn: facing without sprite flip + `TURN`, the clip exit flips it) and replay each attack (`ATTACK`) from the EnemyAttack packet; the attack area follows the clip's root motion and hits the follower's local Penitent. Its tree caches `GetTarget` once (Filter, max 1) and passes it to `Chase(Vector3)`, so `EnemyLiveChaseTargetPatch` makes the chase follow the committed player; `DistanceToTarget` and `TargetCanBeVisible` already read `Enemy.Target`. Vanilla `NunAttackBehaviour.OnStateExit` turns the Nun toward the local Penitent after every attack; online the host turns toward its committed target and a follower leaves facing to snapshots (`NunAttackExitTargetPatch`). No hurt animation: hits blink (`SyncHitOnDamage`). Death: `Behaviour.Death()` (tree off, `DEATH`, attack area off), the clip exit destroys the Nun. **Execution disabled online.**
- **Shield maiden (`ShieldMaiden`, EN24 — `shieldmaiden`).** Implemented, untested. The host runs the tree (`ShieldMaiden.asset`: wander, chase a target the vision cone sees, attack in range). Its behaviour has its own `Update` (tree start once in range, parry recovery), so followers turn the component off; they walk/stop and face from snapshots (vanilla turns are instant) and replay each attack (`ATTACK`) from the EnemyAttack packet, whose `AttackAnimationEvent` hits the follower's local Penitent. The front guard is animator-driven (an animation event raises the shield, the attack state lowers it), so a follower playing the same clips guards like the host's copy, and a hit resolves on the attacker's copy. Parry: the player who parries the copy they see staggers that copy (`PARRY`, `maxParryTime` 0.6 s); on followers the handler runs that recovery timer, and a parry on the host's copy is mirrored as `SpecialState` 1. An attack packet arriving during a stagger is not replayed (the trigger would fire late). The tree caches `GetTarget` for `Chase(Vector3)` (`EnemyLiveChaseTargetPatch`). Followers skip the push-apart between overlapping enemies (`MotionLerper`), which would fight the snapshot position. Flash on hits (`SyncHitOnDamage`), `DEATH` played once. **Execution disabled online.**
- **Bishop (`Bishop`, EN14 — `bishop`).** Implemented, untested. The host runs the tree (`BishopBT`): while `PlayerHeard` or `PlayerSeen`, look at `Enemy.Target` and chase it, or stop and attack within `MinDistanceToTarget`; otherwise wander and turn. `Target` and `DistanceToTarget` are bound live to the Bishop, so no chase patch is needed; the sensors only react to the local Penitent, so the host also drives them from puppets (`EnemyRemotePerception`, as the WaxCrawler). Followers keep the tree stopped (`BlockFollowerBehaviourStart`: vanilla restarts it after every hurt clip and when the controller re-enables in range) but keep the behaviour component on, since its methods need the `Bishop` reference its `OnStart` sets (also set on attach). They take position from snapshots, the `CHASING` bool from the snapshot's walking flag, and turn through the vanilla `TURN` clip, which flips the facing itself when it starts, so a follower only requests it from Idle or Chasing (the states with a TURN transition). The host calls `Attack()` on every tree tick in range, so the attack is relayed on the Attack state's entry (`GenericEnemyAttackBehaviour`), one packet per attack; the follower's `SpearAttack` event hits its local Penitent. Hits play `HURT` and blink; the knock-back tween (`HitDisplacement`) runs on the host only (for a remote hit, away from the nearest remote player) and reaches followers through snapshots. Death plays the Death clip once (its exit destroys the Bishop). **Execution disabled online.**
- **Shared guards (`EnemySyncGuards.cs`):** execution is now disabled through `EnemySyncHandler.DisableExecutionOnline` (CrossCrawler, Acolyte) instead of a CrossCrawler-only patch.
- **Attack replay is now generic:** `EnemyDeathSyncManager.ApplyRemoteAttack` calls the handler's `ApplyRemoteAttack` instead of a WheelCarrier type check. WheelCarrier behaviour is unchanged, but re-check one WheelCarrier attack in the next multiplayer test.

## Family assessments (decompiled code, not tested)

| Enemy | Class | What it needs | Effort |
| --- | --- | --- | --- |
| Stone thrower | `Stoners` | Rise state, throw replay, death clip | Small — done |
| Acolyte | `Acolyte` | Walk/attack/hurt/death, trigger-sensor perception, parry and execution | Done without execution (disabled online); parry local only |
| Jumper | `Jumper` | Physics jump, phase-driven animator | Done (phase as SpecialState) |
| Walking tomb | `WalkingTomb` | Patrol/attack state machine, front guard, execution | Done without execution (attack bool as SpecialState) |
| Runner | `Runner` | Chase/idle state machine, turn-around, scream/frenzy, contact damage, execution | Done without execution (run/scream/turn as SpecialState) |
| Reek | `ExplodingEnemy` | Fool-like walker, turn clip, explosion death, off-camera despawn | Done (despawn skipped online) |
| Nun | `Nun` | Walk/turn/attack/death, cached chase target, attack-exit turn to the local Penitent, execution | Done without execution |
| Shield maiden | `ShieldMaiden` | Walk/attack/death, animator-driven front guard, parry stagger, overlap push-apart, execution | Done without execution (parry as SpecialState) |
| Bishop | `Bishop` | Hearing/sight wake, chase bool, turn clip that flips on entry, per-tick attack calls, hurt knock-back, execution | Done without execution |
| Cross crawler | `CrossCrawler` | Walk/attack/hurt/death, **execution** (`EntityExecution`, `Behaviour.Execution()`), configurator override | Done without execution (disabled online) |
| Flagellant | `NewFlagellant` (all three flagellant targets) | Code state machine (idle/patrol/chase/attack/hurt/falling/death), walk/run bools, heavy + fast attack, dash, **parry and execution** | Largest of the three |

## Open issues

- **WheelCarrier death blink:** one-frame stagger/blink on P1 after death. Death still syncs. Low priority; cause unknown. Investigate with the opt-in probe or frame-by-frame evidence, not guesses.
- **Wax heard-but-not-seen:** the native graph wakes through a Penitent-tagged hearing-sensor `TriggerStay` → `LookAtTarget` → `Rise()`. The adapter's direct wake gates on vision; hearing parity is not established. Do not change it speculatively.
- **Wax animator:** `Appear → Crawling`, `Crawling → Disappear` on `HIDE`; `Disappear` has no exit. The follower uses `Animator.Play("Disappear", 0, 0f)` rather than `Hide()`.
- *Dropped by the user:* HP-label drift while Wax submerges. Do not investigate.

## Hard rules

Do **not**:

- reintroduce timeout-based mirror auto-recovery;
- call native `Parry` / `Execution` / `Alive` on a non-owner;
- patch the `Execution.OnUse` iterator;
- trigger every animator that declares `USED`.

See [investigations/WHEELCARRIER_EXECUTION_CHAIN.md](investigations/WHEELCARRIER_EXECUTION_CHAIN.md) for why. Also: `WheelCarrierVisualProbe.DescribeClip` is used functionally by presentation cleanup and must not be disabled along with the visual logger.

## Future work: multiplayer debug spawning

Implemented (protocol 16) and user-validated: see [DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md). Constraints that shaped it:

- Resolve camera-relative placement on the typing client and send world position, enemy choice and scene to the scene host; never convert per camera.
- Current identity relies on authored spawn points, so matching positions or a local `Instantiate` alone cannot pair instances across clients. A targeted identity or protocol change will likely be needed; neither is proven yet.
- Start with both players in one scene and one Fool. Then address cleanup, scene transitions, late joins, authority hand-offs, cache and generation/revision behaviour before expanding.
