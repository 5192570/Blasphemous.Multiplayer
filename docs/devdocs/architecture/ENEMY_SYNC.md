# Enemy sync: architecture

How enemies are shared between players. Per-enemy details are in [../enemies/](../enemies/README.md); the parry core is in [PARRY_AND_EXECUTION.md](PARRY_AND_EXECUTION.md); message types are in [PROTOCOL.md](PROTOCOL.md).

## Model

- **Scene authority.** Per scene, one client is the authority, chosen by the server (`SceneAuthorityManager`; in tests, the host who enters first). It runs the native AI and publishes snapshots. Every other client is a **follower**: its copy has the AI off and is posed from snapshots.
- **Each player fights a local copy.** Hits, parries and the enemy's attacks on a player's own body resolve on that player's machine; the authority referees HP, death, staggers and attack starts (see [../RULES.md](../RULES.md#design-intent)).
- **Identity per spawned instance.** An enemy is identified by its authored spawn point (`SpawningId` plus position), or by a server-assigned `DEBUG|<seq>|<target>` ID for debug spawns ([DEBUG_TOOLS.md](DEBUG_TOOLS.md)). `EnemyDeathSyncManager` keeps generation and revision numbers so deaths and respawns stay consistent.
- **Opt-in by type.** `EnemySyncManager.HandlerTypes` maps an enemy class to its adapter (`EnemySyncHandler` subclass). It is the only gate. Unlisted enemies stay fully native (and desync online).

## Lifecycle

1. `Entity.Started` → `EnemySyncManager` attaches the handler and an `EnemySync` component (offline too; offline the copy is simply its own authority).
2. `EnemySync` resolves the scene authority and an **epoch** from the server. `SetAuthority` tells the handler which role it plays; a role or epoch change resets the follower's snapshot baseline and calls `OnAuthorityContextChanged`.
3. **Authority:** runs the native AI, picks a target every frame (`UpdateTarget`, below), sends snapshots.
4. **Follower:** keeps the tree, behaviour or state machine off (per handler), applies snapshots, replays attacks and special states.
5. **Hand-over:** when the authority player leaves the room, a follower copy becomes the authority. Handlers clear mirrored presentation (for example the boomerang thrower and the Menina stop first, `911c10d`). Leftovers in older handlers: [BACKLOG.md](../BACKLOG.md#open-issues).

`EnemySync` forces each registered enemy's main Animator to `AlwaysAnimate`: prefabs use `CullCompletely`, which froze the authority's AI off screen.

## Snapshots

| Value | Constant |
| --- | --- |
| Send interval | 0.08 s (`SnapshotInterval`) |
| Heartbeat when nothing changed | 0.5 s (`SnapshotHeartbeatInterval`) |
| Peer snapshot timeout | 1 s |
| Follower smoothing | time constant about 55 ms |

A snapshot carries position, facing, health, a walking flag and one **SpecialState** byte whose meaning belongs to each handler (attack phase, parried, rolling, animator state...). Each handler checks its own values; the byte is not capped, but `254` is reserved for an open execution window (history: capped 0–2 until protocol 17, 0–7 until 20, which silently dropped snapshots of the jumper and jar thrower).

Followers trail the authority by the interval plus smoothing plus network. Players look tighter because they send every frame. Smoothing work is deferred ([BACKLOG.md](../BACKLOG.md#deferred)).

## Hits, damage and death

- **A follower's hit** on its own copy is captured by `EnemyDeathSyncManager.TryCaptureLocalHit` (attacker = the local Penitent or one of its children; skill hits that fail this are [../plans/SKILL_HITS.md](../plans/SKILL_HITS.md)) and sent as `EnemyDamageReport` to the authority, which applies it.
- **The hit cue** (`EnemyHit`) makes every copy play its reaction: handlers with `SyncHitOnDamage` flash or play hurt. Health arrives with snapshots.
- **Predicted death suppression.** A follower's copy is not dead until the authority confirms: `EnemyPredictedDeathSuppression_Patch` keeps it at 1 life. So a guest's killing hit lands first as an ordinary hit and the synced death arrives a moment later.
- **Death transport** (`EnemyDeath`) is generic; **death presentation** is per handler and never generalised. Watch for an animator whose pending `HURT` blocks the death trigger (the Reek stood dead until `ApplyDeath` cleared the triggers and played the death state directly; see [../enemies/reek.md](../enemies/reek.md)).
- **Scripted deaths** with no damage (a chasing head touching a player) use `ReportScriptedDeath`: the host commits, a guest sends a lethal report.

## Attacks

- **Relay.** `EnemyAttackRelay` hooks a native attack start on the authority and sends `EnemyAttack`. The follower's handler replays it (`ApplyRemoteAttack`), usually by setting the same animator trigger or bool. A replay that the handler refuses logs `Attack not replayed by handler`.
- **Local damage.** The follower's own clip events arm its own weapon, so its attack hits its **local** Penitent. Puppets have no collider, so an attack never hits a remote player on the wrong screen.
- **Projectiles** fired by a follower aim at the nearest player on the side the copy faces (`EnemyPlayerTargets`). Shots whose destruction must match (roller, axe roller) are numbered by `EnemyShotTracker`. Dropped objects (coward trapper's traps) use `EnemyPropSync`.

## Targeting (authority)

- **Nearest player with commitment.** `EnemySync.UpdateTarget` picks the nearest of the local Penitent and every active puppet, calls the handler's `SetTarget`, and keeps it for `TargetCommitmentDuration` (1.25 s by default), so the enemy does not flip between players. During the window the committed target is re-applied every frame so the AI cannot silently replace it.
- **Reach rule** (co-op exception, user-approved; `EnemyReach.cs`). Handlers opt in with `PrefersReachableTargets` (old flagellant, acolyte, new flagellant; flyers, ranged and static enemies do not). With more than one player:
  - *Reachable* ports vanilla `NewFlagellantBehaviour.CanReachPosition`: height difference at most 4, and floor within 1 unit under 10 points from 0.25 above the enemy's feet toward the target's x. The feet are the floor found below the pivot (pivots differ: the acolyte's is about 1.7 above its feet); no floor found (mid-air) counts as reachable. Results are cached per player for 0.25 s.
  - It commits to the **nearest reachable player within 10 units**, else the nearest player (vanilla).
  - The commitment never holds an unreachable player: it chooses again each update, so the enemy turns before its next attack. An attack already started is not cut.
  - Leaving an unreachable target, or when its sensors see only an unreachable player while the reachable target is behind it, it **turns** toward the reachable one (`EnemySync.TurnToward`), so its own forward senses take over.
  - `dbg enemies` shows `reach=True/False` per player for these enemies.

## Perception of remote players

Puppets (remote players) have no physics collider, so vanilla sensors never notice them. On the authority:

| Mechanism | What it covers |
| --- | --- |
| `EnemyRemotePerception` | Collision-sensor enemies (`PlayerSeen`/`PlayerHeard` backing fields: WaxCrawler, Bishop, Firethrower, Menina, rollers...). A puppet is tested with the local Penitent's own collider boxes (`PenitentFootprint`, remeasured every 2 s, one `[Footprint]` log per sensor kind), so it is noticed at the same range as the host (`2caedfd`). |
| `VisionConeRemotePlayerPatch` | `VisionCone.CanSeeTarget` accepts a puppet when the line to it is clear (`RemotePlayerLineOfSight.IsClear`, which ignores any player's collider). |
| `RemoteTriggerSensorBridge` + `CheckTrigger2DRemotePlayerPatch` | NodeCanvas `CheckTrigger2D` sensors (acolyte, old flagellant, bell carrier). Handlers register their visual and hearing sensors. The bridge reports a puppet inside a sensor and saves it as the tree's target. Rules: while the committed player is in **any** registered sensor, every sensor saves that player (no turning back and forth, `5bc26a4`); when the sensors pick another player, the commitment follows it (`ed0a240`); a reachable committed player is kept over an unreachable sensed one (reach rule); a saved puppet destroyed by its player leaving is reset to the local Penitent before the tree reads it (`9ec2855`). |
| `CheckLOS2DRemotePlayerPatch` | NodeCanvas `CheckLOS2D` fails on any collider other than the agent's and the target's. The puppet's PvP hurtbox (the `Sword` child, `OtherPlayerAttackScript`) sits on the Enemy layer, which some trees test, so a player standing in line blocked sight. The postfix re-tests with players' colliders ignored (`511b74b`, `1195457`); it reads private fields through `FieldRefAccess` and disables itself after any error. |
| `WheelCarrierRemotePlayerVisionPatch` | The WheelCarrier's own vision. |

Trees that cache their first target (`GetTarget` under a once-only filter) chase the live committed target online (`EnemyLiveChaseTargetPatch`: Nun, shield maiden, firethrower; the cross crawler has its own `CrossCrawlerChaseTargetPatch`).

## Shared guards and helpers

| Helper | Role |
| --- | --- |
| `DisableExecutionOnline` (handler flag) | Execution off while connected: a killing hit just kills. Exception: a player with `coopExecutions` on ([PARRY_AND_EXECUTION.md](PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)). |
| `BlockFollowerBehaviourStart` / `EnemyFollowerBehaviourStartGuard` | Vanilla restarts trees after hurt, parry or `EnablePhysics`; a follower's tree must stay off. |
| `SyncHitOnDamage` (handler flag) | Play the hit reaction (flash, hurt) on every copy. |
| `EnemyParrySync` | Two-way parry core. |
| `EnemyReach` | Reach test for the reach rule. |
| `EnemyShotTracker`, `EnemyPropSync` | Shared projectiles and dropped objects. Prop ops: 0 spawned (host), 1 broken (anyone), 2 guarded (legionary spin). |
| `EnemyPlayerTargets` | Nearest player on the side the copy faces (follower aims). |
| `VanillaInputTraceFilterPatch` | Drops the game's `[TRACE][INPUT] The input blocker PLAYER_LOGIC` log spam. |

## Follower recipes

Patterns that recur across handlers; check each when porting.

- **Turn off what drives the AI:** stop the behaviour tree, disable the behaviour component or code state machine, often the controller. Some vanilla code re-enables a component every frame (`BellCarrier.OnUpdate`, `CowardTrapper.OnUpdate`): patch the update instead.
- **Fields set only in `OnStart`** are null on a follower whose behaviour never started (Runner, Reek, Bishop, axe roller): set them on attach.
- **Self-movement on followers** (motion lerper lunges, DOTween pushes, displacement tweens, clip-driven walks) fights the snapshots: skip it on followers; the snapshots carry the movement.
- **Turns toward the local Penitent** in vanilla (attack-exit turns, hurt turns) are wrong online: the authority turns toward its committed target; a follower leaves facing to snapshots.
- **Bools held by the authority** (`ATTACK`, `RUN`, `CHASING`...) travel as SpecialState; one-shot actions need a counter or alternating sets so two actions between snapshots still replay twice (new flagellant, legionary).
- **Hand-over:** a follower copy promoted to authority must drop mirrored movement (call vanilla `StopMovement()`), clear timers it never ran, and be marked awake if it mirrored any movement.
- **Despawn rules tied to the local camera** (the Reek's off-camera vanish) are skipped online.

## Adding a synced enemy

1. **Classify first** (decompiled code and prefab export): classes, movement mechanism (`NPCInputs`, transform, physics, path), animator, sensors or tree, damage and death hooks, parry and execution, prefab or scene dependencies. Separate evidence from hypotheses.
2. Write the thin adapter for its authority, walk, attack, hit and special-state verbs.
3. **Death presentation:** check the animator's Any State transitions in order (the controller YAML in the prefab repo; an earlier session used a scratch script, `ac.py`, that is not in either repo). If Any State → Hurt (no transition to self) is listed before Any State → Death, have `ApplyDeath` clear the pending reaction triggers and `Play` the death state.
4. Add one row to `HandlerTypes`, and its debug spawn target if spawnable. A row turns on tracking, HP, damage **and** death transport together; for a movement-and-HP-only stage, first propose an explicit gate change. Death *transport* is generic; death *presentation* stays per adapter and is never generalised.
5. Copy [../enemies/_TEMPLATE.md](../enemies/_TEMPLATE.md), add its row to the enemy table and its block to [../TESTING.md](../TESTING.md).
6. Test representative prefab variants. Never mass-register by class name; bosses have their own layer ([BOSS_REPLAY.md](BOSS_REPLAY.md)) and scripted enemies are out of scope.

## Diagnostics

- **`dbg enemies`**: one `[EnemyDebugDump]` line per synced enemy near you: authority, distance to each player (`reach=` for reach-rule enemies), plus the handler's `DescribeAiForDebug` (old flagellant, new flagellant, acolyte, WaxCrawler).
- **`EnemyDiagnostics`**: per-enemy switches, all off by default (for example `EnableCombatStateDiagnostics` adds `[CombatStateDiag]` lines for every parry report sent and received).
- **Log tags** worth searching: `[EnemySyncDiag]` (registration, authority), `[EnemyRevision]`, `[EnemyAttackSync]`, `[EnemyDamageSync]`, `[CombatStateSync]` (parry), `[EnemyGuardSync]`, `[EnemyTargetDiag]` (sensor and reach switches), `[EnemyDebugDump]`.
- **HP labels** (`EnemyHpDebugDisplay`) are on by default and stay on.
- **Performance:** unchanged snapshots fall back to the heartbeat; spawn identities are cached; no follower slowdown noticed. Off-screen animation cost of `AlwaysAnimate` is unmeasured.
