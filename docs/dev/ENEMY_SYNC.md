# Enemy sync

How enemies are shared between players, what has been validated, what is still open, and the rules learned the hard way.

## Model

- **Scene host authority.** Per scene, one client is the authority (server `SceneAuthorityManager`). It runs native AI and publishes snapshots; other clients show a puppet.
- **Per spawned instance.** Each enemy is identified by its authored scene spawn point (`SpawningId` plus position). Generation/revision numbers in `EnemyDeathSyncManager` keep death/respawn consistent.
- **Opt-in by type.** `EnemySyncManager.HandlerTypes` is the only gate. A row maps an enemy class to a thin adapter (`EnemySyncHandler`). Unsupported enemies are left fully native.
- Protocol version: **15**.

Keep this model. Avoid a broad sync redesign, speculative tier hierarchies or capability registries without a demonstrated need.

## Components

| File | Role |
| --- | --- |
| `EnemySyncManager.cs` | Registration table; attaches handler + `EnemySync` on `Entity.Started`. |
| `EnemySync.cs` | Generic authority, identity, snapshots/interpolation, target selection, animator culling policy. |
| `EnemySyncHandler.cs` | Adapter contract: authority on/off, snapshot, hit reaction, death hooks. |
| `FoolEnemySyncHandler.cs`, `WheelCarrierEnemySyncHandler.cs`, `WaxCrawlerEnemySyncHandler.cs` | Enemy-specific translation and presentation. |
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

Implemented (protocol 16), not yet tested in game: see [DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md). Constraints that shaped it:

- Resolve camera-relative placement on the typing client and send world position, enemy choice and scene to the scene host; never convert per camera.
- Current identity relies on authored spawn points, so matching positions or a local `Instantiate` alone cannot pair instances across clients. A targeted identity or protocol change will likely be needed; neither is proven yet.
- Start with both players in one scene and one Fool. Then address cleanup, scene transitions, late joins, authority hand-offs, cache and generation/revision behaviour before expanding.
