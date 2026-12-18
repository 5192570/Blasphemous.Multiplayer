# Debug tools

Console commands for testing enemies without progression-gated rooms. They stay in releases (see [../RULES.md](../RULES.md#policies)). Per-enemy spawn targets and their status: [../enemies/README.md](../enemies/README.md).

## Commands

| Command | Behaviour | Status |
| --- | --- | --- |
| `spawn <target>` | Shorthand for `spawn <target> -relative center`: spawns at the world point under the camera centre. | Validated (user), the everyday spawn |
| `spawn <target> -scene x y` | Exact world coordinates, Z forced to 0, no floor search (like an authored spawn point). Invariant format (`.` decimals). Type HP-label coordinates **with decimals**. | Validated (user) |
| `spawn clear` | Removes every debug-spawned instance, alive or corpse. A removal, not a kill: no death, reward or bestiary event. Never touches authored enemies. Room-wide online. | Validated (user) |
| `spawn catalog` | Read-only list of every loaded enemy prefab: `prefab \| id \| type \| source \| synced \| spawnTarget`. Use it to pick new targets. | Validated (user): 82 prefabs |
| `spawn probe` | Read-only report of prefab sources and cached references. | — |
| `spawn help` | Lists the commands, generated from the target table. | — |
| `dbg immortal [on\|off]` | The Penitent loses no health from hits (`Entity.Damage` amount forced to 0); the hit still lands. Instant kills (pits, some traps) are not blocked. | Validated (user) |
| `dbg attack <1-5>` | Multiplies your hits on enemies, in 0.5 steps; applied before the sync capture, so reports carry the scaled damage. | Validated (user) |
| `dbg execution <heavy\|any\|off>` | `heavy`: every killing heavy hit on an executable enemy opens its execution (kill counter reads as ready). `any`: every hit opens it (`Enemy.DebugExecutionActive`). Online, synced enemies with execution disabled still refuse. | Implemented, untested |
| `dbg enemies` | Logs one `[EnemyDebugDump]` line per synced enemy near you: authority, distances (`reach=` for reach-rule enemies), and the handler's AI description where implemented. | Validated (user) |
| `dbg status` | Shows the cheat state. Cheats are memory-only and reset on restart. | — |

Known safe example: `spawn fool -scene -560 12` in `D01Z01S03` (just left of the authored Fools at about (-553, 11.8)).

## Spawner design (`DebugEnemySpawner.cs`)

It uses the installed game's own prefabs and FMOD catalogs. It bundles no extracted assets, loads no donor scenes and parses no `sharedassets*.assets` / `resources.assets`.

- **Target table.** `DebugEnemySpawner.Targets` is the single explicit table `command → prefab name + enemy ID`; help and the catalog column derive from it. A new target is one row, added after its pair is confirmed from catalog output. No mass registration by class.
- **Exact prefab selection.** Both prefab name and enemy ID must match (excludes, for example, `FoolDemake` / `EV_DMK02`, which shares the Fool class). Order: validated cached reference, preload `PreloadReferenceScriptableAsset.enemyPrefabs`, other loaded enemy prefab assets, an active authored spawn point's prefab. No speculative fallback. (Probe: Fool and WheelCarrier are loaded from the main menu on; 71 preload enemy prefabs, no nulls; cached references stable across transitions.)
- **Direct lifecycle.** Instantiates the prefab under `Core.Logic.CurrentLevelConfig`, sets `EnableBehaviourOnLoad`, applies the level's `EnemyStatsImporter` before `Start`. It does **not** create a spawn point or `SpawningId`, touch consumed spawners or respawn events: debug instances die with their room and never respawn at a Prie Dieu. Native damage, death, rewards, achievements and bestiary are not suppressed: use a disposable save. The mod's normal discovery still attaches HP and sync components; offline, `EnemySync` resolves to local authority, and attack-sync warnings about an unresolved identity are expected and harmless.
- **Facing.** Debug spawns face the player who asked (as `EnemySpawnConfigurator.facingLeft` would); some enemies, like the Menina, never turn on their own.
- **Audio.** Scene `AudioLoader` only registers catalogs for enemy types authored in that scene, so the spawner registers the first loaded catalog owned by the prefab's type (and its associated one), idempotently.
- **Player-spawn signal.** Many enemies finish setup on `SpawnManager.OnPlayerSpawn` (JarThrower and WalkingTomb enable their AI, CowardTrapper activates, several pick the Penitent as target, `EnemyDamageArea` caches it), which fires only on level load. `DebugSpawnPlayerSignal` delivers it to the spawned enemy's own handlers on its first frame and unsubscribes them. If a synced enemy gets a handler that enables its AI, check it against follower authority.
- **Initial target.** Debug spawns get the Penitent as target at creation (the Runner's first frame read a null target otherwise).
- **HP labels** show the game's display name (Fool → Prosylte, WheelCarrier → Zealot) and a second line: the authored spawn point's `-scene x y` (ready to type), `debug spawn`, or `spawn: no authored point`. Enemies with a `BossBalanceImporter` (Legionary) replace `Stats.Life` in their own `Start`; a postfix on `BossBalanceImporter.Start` rebinds the label once.
- **Cleanup.** Only spawner-created instances are tracked; Unity `Destroy` removes them from `Entity.LivingEntities`; the label unsubscribes on destroy.

### Placement (`-relative center`)

| Placement | Targets | Why |
| --- | --- | --- |
| As requested | Fool, WheelCarrier | they settle themselves |
| On floor (feet 0.1 above the floor found below) | WaxCrawler family, HeadThrower, DrownedCorpse, Stoners | they raycast at most 5 units down (or never move) |
| Above floor (+3) | every other target | they settle by moving down `Controller.GroundDist`; placing their feet at the surface made some drop to the floor below |

The floor search raycasts up to 30 units down against the behaviour's `BlockLayerMask` (or the `Floor` layer when that mask is unset, as on many ground enemies). No floor → refused; a point inside terrain → refused ("spawn a little higher"). The log records the collider, layer and distance (`floor=...`). Every non-boss enemy prefab has a kinematic Rigidbody2D; settling depends on each class's own code. Example of why +3: with feet placed at the surface, the acolyte, bell carrier and bishop dropped to the floor *below* (user smoke test, `D01Z01S01` at x=-720, a room with a passage underneath).

`-scene x y` stays exact on purpose: authored mud crawlers sit at designer points with no `Floor` collider below (the mud is not on `BlockLayerMask`), so a strict floor search refused them, and refused `y` typed exactly on a floor's top. Explicit coordinates do not copy an authored spawn point's settings (configurator orientation or tuning). Prefer known safe positions and avoid spawning on top of another enemy.

## Multiplayer debug spawns

**Validated (user, all steps; protocol 16).** `spawn <target>` while connected produces the same enemy on every client in the room; the scene authority runs its AI.

Why it needed so little: every enemy packet names the enemy by plain strings (`sceneName`, `spawnPointId`, `generation`, `epoch`, `revision`), and the server never interprets `spawnPointId`; it checks only scene, host and epoch. A debug instance with an agreed ID uses every existing packet unchanged (generation always 0), and authority stays per scene (`SceneAuthorityManager`).

- **Request** (`TryRequestNetworkSpawn`): the typing client validates the target, refuses types without a sync handler, resolves the final position locally, and sends `op 0, scene, target, x, y`. `spawn clear` sends `op 1, scene`.
- **Server** (`receivePlayerEnemyDebugSpawn`): checks the sender is in that scene, the target is `[a-z0-9]{1,64}` and the coordinates are finite; assigns `DEBUG|<sequence>|<target>` (never reused in a session); sends it to everyone in the scene, **requester included**, so every client spawns from the same message.
- **Apply** (`ApplyNetworkSpawn`): ignored in another scene or for an unknown target; spawns at the exact position, registers the instance under the server ID in `DebugEnemyRegistry`, names it `Debug<Prefab>_DEBUG|…`.
- **Identity:** `EnemyDeathSyncManager.TryResolveIdentity`/`TryResolveEnemy` check the registry first, then authored spawn points. Packets for an unknown debug ID are dropped and logged (no pending queue); the next heartbeat corrects state. `ResetSession` clears the registry.
- **Clear** (`ApplyNetworkClear`): every client in the room removes its tracked debug instances.
- **Decisions:** registry instead of synthetic spawn points (those would need private fields and would pull the enemy into native spawn persistence); one packet type (`EnemyDebugSpawn` 26, op 0 spawn, op 1 clear); only `EnemySyncManager.Supports` types online, others refused with a message.
- **Test result (user, protocol 16):** spawn by either player, movement, HP, attacks, death, clear, refusal of unsynced types, leave and re-enter (no ghosts) all passed. Step 7, host leaves mid-fight: the debug Fool kept working on the remaining client.

Limits:

- **Late joiners** do not receive earlier debug spawns (deferred). Possible later: the server keeps live debug spawns per scene and replays them on `EnterScene`.
- Hand-over tests need an authored enemy: in the Menina and boomerang tests (B11, B7) a debug enemy did not outlive its spawner leaving the room. (This differs from the protocol 16 step 7 result above; not investigated.)
- Room transitions destroy instances on every client; IDs are not reused.

## Not yet spawnable (tiers)

| Tier | Prefabs | Status |
| --- | --- | --- |
| 2. Flyers and floaters | BellGhost ×2, ChainedAngel ×2, FlyingPortrait, GhostKnight, LanceAngel, PatrollingFlyingEnemy ×2 (+ `_Cannon`) (ChasingHead and ExplodingHead are synced as the head thrower's heads) | Not added. Check patrol routes (`FlyingPatrollingEnemySpawnConfigurator`), skip the floor search. |
| 3. Need room objects | ChimeRinger (scene `TriggerTrapManager`; removed after NREs, user-observed), GoldenCorpse (`GoldenCorpseAwakener`), CauldronNun (`CauldronTrap`s), MeltedLady/InkLady (teleport points), ReekLeader (`ReekSpawnPoint`s), WallEnemy ×6, Swimmers ×2, HomingTurret, ShooterProcessioner ×2 | Not added. One at a time after reading setup code. |
| 4. Excluded | CollectibleCherubCaptor, Isabel, LionHead, Menina_Prison (scripted Menina variants: the `Menina` class syncs in their own scenes, untested), Legionary_Special, OldFlagellant (no ID), Demake variants, TrinityMinion, Pontiff husks, bosses | Out of scope |

Before tier 1 was added, each class's decompiled namespace was scanned for scene-object lookups (`FindObject(s)OfType`, `GameObject.Find`, spawn points, waypoints, teleport points, PlayMaker, flags). The scan missed level-load dependencies (`OnPlayerSpawn`, the ChimeRinger's trap manager), which the smoke test caught. Spawn-point configurators: `EnemySpawnConfigurator` only sets orientation and calls `ReadSpawnerConfig` (`dontWalk`, float params), overridden by `CauldronNun`, `WheelCarrier`, `RangedBoomerang` and `CrossCrawler`; without one, defaults apply. Tier 3 details: the ChimeRinger rings the scene `TriggerTrapManager` through `GlobalTrapTriggerer` (NRE in `OnStart` and on every ring without one); MeltedLady/InkLady deactivate without `MeltedLadyTeleportPoint`s.

A tier 1 smoke test for a new target: offline, flat ground, `spawn <target>`; it lands on the floor (log `floor=`), notices you, moves and attacks, takes damage and dies with sound, and logs no errors. A failing target is removed or moved to tier 3; it does not block the others.

## Files

- `SpawnCommand.cs`: console commands, parsing, camera-centre conversion.
- `DebugCheatCommand.cs`: `dbg` commands and the enemy dump.
- `ProgressSync/DebugEnemySpawner.cs`: target table, lifecycle, audio, tracking, multiplayer request and apply.
- `ProgressSync/DebugEnemyRegistry.cs`: server IDs ↔ instances.
- `ProgressSync/EnemyPrefabCatalog.cs`: prefab resolution, cache, catalog listing.
- `ProgressSync/EnemyPrefabProbe.cs`: `spawn probe` (diagnostic).
