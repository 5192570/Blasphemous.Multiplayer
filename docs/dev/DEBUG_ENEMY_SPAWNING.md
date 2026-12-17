# Debug enemy spawning

## Status

Debug tool for testing ordinary enemies without needing progression-gated rooms. Offline it spawns any target; while connected it spawns only synced types, for everyone in the room, via the server ([DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md)).

Debug spawns face the player who asked for them, as an authored spawn point's `EnemySpawnConfigurator.facingLeft` would. Prefabs face right, and some enemies (the Menina) never turn on their own.

### Spawn targets and sync

"Synced" means `EnemySyncManager` has a handler for the class (variants such as `acolyteb` or `mudcrawler` share their base class's handler). "Combat" is explained below the table. "Multiplayer" is the debug-spawn sync test plan. Validated = user-tested in game.

| Target | Prefab / ID | Placement | Combat | Offline spawn | Synced | Multiplayer debug spawn |
| --- | --- | --- | --- | --- | --- | --- |
| `fool` | `Fool` / `EV11` | As requested | — | ✅ Validated | ✅ `FoolEnemySyncHandler` | ✅ Validated |
| `wheelcarrier` | `WheelCarrier` / `EV10` | As requested | R X | ✅ Validated | ✅ `WheelCarrierEnemySyncHandler` | ✅ Validated |
| `waxcrawler` | `WaxCrawler` / `EN06` | On floor | — | ✅ Validated | ✅ `WaxCrawlerEnemySyncHandler` | ✅ Validated |
| `mudcrawler` | `MudCrawler` / `EV08` | On floor | — | ✅ Validated | ✅ same (`WaxCrawler` class) | ✅ Validated |
| `sewercrawler` | `SewerCrawler` / `EV12` | On floor | — | ✅ Validated | ✅ same (`WaxCrawler` class) | ✅ Validated |
| `stoners` (stone thrower) | `Stoners` / `EN05` | On floor | — | ✅ Spawns and behaves offline (user) | ✅ `StonersEnemySyncHandler` | ✅ Validated (user), including a guest alone |
| `acolyte` | `Acolyte` / `EN02` | Above floor | R X | ✅ Spawns and behaves (user) | ✅ `AcolyteEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `acolyteb` | `AcolyteVariant_B` / `EV02` | Above floor | H X | ✅ Spawns and behaves (user) | ✅ `AcolyteEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `axeroller` | `AxeRoller` / `EN201` | Above floor | X | ✅ Spawns and behaves (user) | 🟡 `AxeRollerEnemySyncHandler` (no execution online) | 🟡 Implemented, untested |
| `bellcarrier` | `Bell Carrier` / `EN03` | Above floor | — | ✅ Spawns and behaves (user) | ✅ `BellCarrierEnemySyncHandler` | ✅ Validated (user); retest the wall crash where there are walls on both sides |
| `bishop` | `Bishop` / `EN14` | Above floor | X | ✅ Spawns and behaves (user) | ✅ `BishopEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `cowardtrapper` | `CowardTrapper` / `EN29` | Above floor | — | ✅ Works after the player-spawn signal fix (user) | ✅ `CowardTrapperEnemySyncHandler` | ✅ Validated (user), shared traps included |
| `crosscrawler` | `CrossCrawler` / `EN13` | Above floor | H X | ✅ Spawns and behaves (user) | ✅ `CrossCrawlerEnemySyncHandler` (no execution online) | ✅ Validated (user), including chasing the guest |
| `drownedcorpse` | `DrownedCorpse` / `EN203` | On floor | — | ✅ Spawns; unkillable by design (its Damage() only vanishes it). HP label 500/9999 cosmetic | ✅ `DrownedCorpseEnemySyncHandler` | ✅ Validated (user); small run-start lag deferred |
| `firethrower` | `Firethrower` / `EN21` | Above floor | — | ✅ Spawns and behaves (user) | ✅ `FirethrowerEnemySyncHandler` | ✅ Validated (user) |
| `flagellant` | `Flagellant` / `EN01` | Above floor | R X | ✅ Spawns and behaves (user) | ✅ `NewFlagellantEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `flagellantb` | `FlagellantVariant_B` / `EV01` | Above floor | R X | ✅ Spawns and behaves (user) | ✅ `FlagellantEnemySyncHandler` (older `Flagellant` class, not `NewFlagellant`; no execution online) | ✅ Validated (user) |
| `newflagellant` | `NewFlagellant` / `EN01` | Above floor | R X | ✅ Spawns and behaves (user) | ✅ `NewFlagellantEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `headthrower` | `HeadThrower` / `EN09` | On floor | — | ✅ Spawns heads; no throw animation exists in its code (vanilla) | ✅ `HeadThrowerEnemySyncHandler` (heads shared) | ✅ Validated (user) |
| `headthrowerexploding` | `HeadThrower_Exploding` / `EN09` | On floor | — | ✅ Same as `headthrower` | ✅ `HeadThrowerEnemySyncHandler` (heads shared) | ✅ Validated (user) |
| `jarthrower` | `JarThrower` / `EN32` | Above floor | — | ✅ Works after the player-spawn signal fix; scene change and clear OK (user) | ✅ `JarThrowerEnemySyncHandler` | ✅ Validated (user) |
| `jumper` | `Jumper` / `EN22` | Above floor | — | ✅ Spawns and behaves (user) | ✅ `JumperEnemySyncHandler` | ✅ Validated (user); the peak hang was the 0–2 special-state cap, fixed in protocol 17 |
| `jumperb` | `JumperVariant` / `EV24` | Above floor | — | ✅ Spawns and behaves (user) | ✅ `JumperEnemySyncHandler` | ✅ Validated (user) |
| `legionary` | `Legionary` / `EN34` | Above floor | R G | ✅ Spawns, AI works (user). Takes damage only from ripostes (probe log: 30 per riposte, 150 with `dbg attack 5`; normal hits guarded) — vanilla design. HP label stuck at full: fixed, validated (user) | ❌ No handler | 🚫 Refused while connected |
| `menina` | `Menina` / `EN15` | Above floor | X | ✅ Spawns and behaves (user). It only senses and walks forward and never turns, so it first stayed dormant when spawned facing away; debug spawns now face the requester | ✅ `MeninaEnemySyncHandler` (no execution online) | ✅ Validated (user); the hand-over line needs an authored Menina (a debug enemy does not outlive its spawner leaving) |
| `nun` | `Nun` / `EN12` | Above floor | X | ✅ Spawns and behaves (user) | ✅ `NunEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `rangedboomerang` | `RangedBoomerang` / `EN17` | Above floor | — | ✅ Spawns and behaves (user) | ✅ `RangedBoomerangEnemySyncHandler` | ✅ Validated (user), boomerang parry included |
| `rangedboomerangb` | `RangedBoomerang_Var` / `EV22` | Above floor | X | ✅ Spawns and behaves (user) | ✅ `RangedBoomerangEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `reek` | `Reek` / `EN08` | Above floor | — | ✅ Spawns and behaves (user) | ✅ `ReekEnemySyncHandler` | ✅ Validated (user), including the guest's death fix |
| `roller` | `Roller` / `EN20` | Above floor | X | ✅ Spawns and behaves (user); no collision or contact damage, apparently by design | 🟡 `RollerEnemySyncHandler` (no execution online) | 🟡 Implemented, untested |
| `runner` | `Runner` / `EN33` | Above floor | X | ✅ Spawns and behaves (user). One `NullReferenceException` per spawn in `RunnerBehaviour.OnUpdate`: its first frame read `Target` before the player-spawn signal set it. Debug spawns now get the Penitent as target at creation; retest clean (user) | ✅ `RunnerEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `shieldmaiden` | `ShieldMaiden` / `EN24` | Above floor | R G X | ✅ Spawns and behaves (user) | ✅ `ShieldMaidenEnemySyncHandler` (no execution online) | ✅ Validated (user) |
| `viciousdasher` | `ViciousDasher` / `EN26` | Above floor | R X | ✅ Spawns and behaves (user) | ✅ `ViciousDasherEnemySyncHandler` (no execution online) | ✅ Validated (user), two-way parry included |
| `walkingtomb` | `WalkingTomb_King` / `EV21` | Above floor | G X | ✅ Spawns and behaves (user): patrols rather than chasing, attacks a player in front and in range, immune from behind | ✅ `WalkingTombEnemySyncHandler` (no execution online) | ✅ Validated (user), guard included after the `IsGuarding` fix |

**Combat** (from the prefabs' `IsExecutable` and the decompiled classes; not all observed in game):

- **R** — reacts to a parry: the riposte opens it up. Without R, a parry just bounces you back (CrossCrawler, user-observed).
- **H** — its attack is Heavy. The player's parry turns a heavy hit into a guard slide (pushback) and never opens a riposte (vanilla `Penitent.Damage`), so its R, if the class has one, is never reached. User-observed on `crosscrawler` and `acolyteb`.
- **G** — guards ordinary hits on one side (prefab `Guard`): the front for the Legionary and the Shield maiden, the back for the Walking tomb. The Legionary takes damage only from ripostes (probe log).
- **X** — executable. The executable prefab calls `Enemy.Execution`, so a lethal heavy hit, a charged attack or lunge that lands while it attacks, a stun hit, or a triggered riposte stuns it for the finisher. R+X enemies are executed through the riposte; X alone or H+X needs one of the other routes.
- **—** — none of the above. `rangedboomerang` and `bellcarrier` prefabs are not executable; `rangedboomerangb` is.
- **Online:** every synced X enemy has execution disabled while connected (the killing hit kills), until the execution chain is synced (`DisableExecutionOnline` in its handler). WheelCarrier's riposte finisher is the exception, already handled by its adapter.

Placement applies to `-relative center` (`-scene x y` is always exact); it follows each class's own `SetPositionAtStart`:

- **As requested** — Fool, WheelCarrier (validated: they settle themselves).
- **On floor** (feet 0.1 above the floor found below) — classes that raycast at most 5 units down from their root (WaxCrawler family, HeadThrower, DrownedCorpse) or never move to the floor (Stoners).
- **Above floor** (3 units above the floor found below) — classes that settle by moving down `Controller.GroundDist`, like the Fool. Placing their feet at the surface made Acolyte, BellCarrier and Bishop drop to the floor *below* (user smoke test, D01Z01S01 at x=-720, which has a passage underneath); AxeRoller happened to survive it.

The HP label subscribes to `Stats.Life.OnChanged` when the enemy starts. Enemies with a `BossBalanceImporter` (the Legionary's `LegionaryBalanceImporter`) replace `Stats.Life` with a new object in the importer's own `Start`. Unity may run that after the enemy's `Start`, so the label stayed on the discarded object. This also applies to authored Legionaries. A postfix on `BossBalanceImporter.Start` rebinds the label once. There is no per-frame polling.

The HP label shows the game's display name (`Entity.EntityName`, e.g. Fool → Prosylte, WheelCarrier → Zealot, Legionary → SOLDIEROFTHEANNOINTEDLEGION), not the spawn target name.

Totals: 34 targets (ChimeRinger removed, see tier 3): 31 synced and validated in multiplayer; `roller` and `axeroller` synced, untested; `legionary` has no handler yet (refused while connected; planned with the parry work).

**Player-spawn signal.** Many enemies finish setup on `SpawnManager.OnPlayerSpawn` (JarThrower and WalkingTomb enable their AI, CowardTrapper activates, BellCarrier/Runner/RangedBoomerang/Roller/ShieldMaiden pick the Penitent as target, `EnemyDamageArea` caches it). It fires only on level load, so mid-level spawns stayed inert and their leftover subscriptions threw on the next level load (JarThrower). `DebugSpawnPlayerSignal` delivers it to the spawned enemy's own handlers on its first frame and unsubscribes them. If a synced enemy ever gets a handler that enables its AI, check it against follower authority.

### Commands

| Command | Status |
| --- | --- |
| `spawn catalog` | User-validated: 82 loaded prefabs, targets and sync flags correct |
| `spawn clear` | User/log-validated offline (live, mixed live/dead, authored enemies untouched, HP labels removed); room-wide in multiplayer, user-validated |
| `spawn <target>` | Shorthand for `spawn <target> -relative center`. User-validated (the everyday spawn in every enemy test). |
| `dbg immortal [on\|off]` | Toggle: the Penitent loses no health from damage (`Entity.Damage` amount forced to 0; max health untouched, nothing saved). Instant kills (pits, some traps) are not blocked. User-validated (used while watching the exploding heads). |
| `dbg attack <1-5>` | Multiplies your hits on enemies, 0.5 steps (`EnemyDamageArea.TakeDamage`, runs before the sync capture so reports carry the scaled damage). Memory-only. User-validated (`dbg attack 5` in the Legionary probe: 150 per riposte instead of 30). |
| `dbg execution <heavy\|any\|off>` | `heavy`: every killing heavy hit (combo finisher, lunge, plunge, charged attack, riposte) on an executable enemy opens its execution; the game's kill counter (`ExecutionController.CurrentEnemyCanBeExecuted`) reads as ready. `any`: every hit on an executable enemy opens it at once (`Enemy.DebugExecutionActive`, the flag behind the game's `execution` console command). One prefix/postfix on `Enemy.Execution(Hit)`, which no class overrides; inputs restored after each call. Executable enemies only; online, synced enemies with execution disabled still refuse. Memory-only. Untested. |
| `dbg status` | Shows cheat state. Cheats reset on game restart. |

It uses the installed game's real prefabs and FMOD catalogs. It does not bundle extracted assets, load donor scenes or parse `sharedassets*.assets` / `resources.assets`.

## Commands

| Command | Behaviour |
| --- | --- |
| `spawn help` | Lists the commands (generated from the target table). |
| `spawn <target> -relative center` | Spawns at the world point under the centre of the game camera. |
| `spawn <target> -scene x y` | Spawns at explicit world coordinates; Z is forced to `0`. |
| `spawn clear` | Destroys every remaining debug-spawned instance, alive or corpse. A removal, not a kill: no death, reward or bestiary events. Never touches authored enemies. |
| `spawn catalog` | Read-only list of every loaded enemy prefab: `prefab \| id \| type \| source \| synced \| spawnTarget`, to console and mod log. Use it to pick new targets. |
| `spawn probe` | Read-only report of prefab sources and retained cache references. |

Coordinates use invariant format (`.` decimal separator, no thousands separators); NaN/infinite values are rejected. A known safe example in `D01Z01S03` is `spawn fool -scene -560 12`, just left of the room's authored Fools at about `(-553, 11.8)`.

## Design

### Target table

`DebugEnemySpawner.Targets` is the single explicit table of `command → prefab name + enemy ID`. Subcommands, help and the catalog's `spawnTarget` column derive from it. A new target is one row, added only after its pair is confirmed from catalog output and its checks are agreed. It is not a mass registration by class.

### Exact prefab selection

Both prefab name and enemy ID must match; e.g. this excludes `FoolDemake` (`EV_DMK02`), which shares the Fool class. Resolution order:

1. previously validated cached reference (if alive and still matching);
2. loaded `PreloadReferenceScriptableAsset.enemyPrefabs`;
3. other loaded non-scene `Enemy` prefab assets;
4. an active authored spawn point's selected prefab.

An unavailable prefab gives a clear error; there is no speculative fallback. The probe showed Fool and WheelCarrier loaded from MainMenu onward, 71 preload enemy prefabs with no nulls, and stable cached references across transitions.

### Direct lifecycle

The spawner instantiates the prefab, parents it to `Core.Logic.CurrentLevelConfig.transform`, sets `EnableBehaviourOnLoad`, and applies the level's `EnemyStatsImporter` before Unity `Start`. That mirrors the useful part of native `EnemySpawnPoint.CreateEnemy`.

It deliberately does **not** create a spawn point, assign a `SpawningId`, touch consumed spawners, subscribe to spawn-point death/respawn events or call scene respawn methods. Debug instances therefore die with their room, never respawn at a Prie Dieu, and leave authored spawning untouched.

Native damage, death, rewards, achievements, bestiary and events are **not** suppressed. Use a disposable save.

The mod's normal discovery may still attach HP/sync components; while disconnected, `EnemySync` resolves to local authority. Offline attack-sync warnings about an unresolved identity are expected and harmless.

### Audio

Scene `AudioLoader` only registers enemy audio catalogs for types that have authored spawn points in that scene, so a Fool in an enemy-free room was silent at first. Before instantiating, the spawner picks the first loaded `Core.Audio.EnemiesAudioCatalogs` entry owned by the prefab's runtime enemy type (as `AudioLoader` does) and registers it, plus its associated catalog, through the idempotent `Core.Audio.RegisterCatalog`.

### Cleanup (`spawn clear`)

Only instances the spawner created are tracked. Unity `Destroy` removes the entity from `Entity.LivingEntities` in `Entity.OnDestroy`, and the HP label unsubscribes through `OnDestroyEntity`. References from earlier rooms are already destroyed and are pruned.

## Validation

### Validated in game

| Check | Fool | WheelCarrier |
| --- | --- | --- |
| Spawn at camera centre, falls to ground | Yes (`D01Z02S01`, `(-517, 15.3)`) | Yes (`(-524, 15.3)`, grounded at Y≈11) |
| Spawn at `-scene x y` | Yes | Yes |
| Movement and attacks | Yes | Yes, including parry |
| Damage and death (`ENTITY_DEAD`) | Yes | Yes, via native execution; achievement flag progressed |
| Native SFX | Yes, after catalog registration | Catalog registered, no missing-catalog errors |
| No respawn at Prie Dieu | Yes | Yes |
| Removed on room change; can spawn again | Yes | Yes |
| Authored enemies unaffected | Yes | Yes |

This does not cover multiplayer, every sound, or terrain safety.

### Step 1 checklist

1. `spawn help` lists both targets plus `clear`, `catalog` and `probe`.
2. ✅ `spawn catalog` listed 82 prefabs (preload plus other loaded assets); `fool`/`wheelcarrier` targets marked; crawlers `WaxCrawler EN06`, `MudCrawler EV08`, `SewerCrawler EV12` match the prefab export.
3. ✅ WheelCarrier works at `-scene x y`. (Fool `-relative center` not retested; the path is unchanged.)
4. ✅ `spawn clear` on one live WheelCarrier (`D01Z02S05`): `Cleared 1`, no `ENTITY_DEAD`, no reward.
5. ✅ Two WheelCarriers spawned, one executed natively (`ENTITY_DEAD`, AC27/AC41 progress), then `spawn clear` reported `Cleared 1` with no errors. The count implies the executed one's object was already gone, but the log does not name which instance was cleared.
6. ✅ In `D01Z03S01`, only the debug WheelCarrier was removed; authored enemies stayed.
7. `spawn clear` with nothing spawned reports none remain; after a room change it reports 0 without errors.
8. ✅ HP labels disappeared with the cleared enemy; no NullReference errors.

### Step 2 checklist (crawler family)

Test MudCrawler fully, then quick checks for the other two. The spawner now finds the floor (see "Crawler placement"); the HP labels of authored crawlers show reusable `spawn x y` coordinates.

1. `spawn mudcrawler -relative center` while standing on flat ground: nothing visible at first (crawlers start hidden), then it emerges as you approach.
2. It chases, attacks, submerges after losing you, and re-emerges.
3. It takes damage and dies with `ENTITY_DEAD`; sounds play (emerge, hurt, death).
4. `spawn clear` removes it and the log names it.
5. `waxcrawler` and `sewercrawler`: spawn, emerge, hit, die, sound.
6. ✅ `-relative center` lands on the floor; the log showed `floor=GEO_Block (128x32) (5) (layer Floor) 5 below at y=8`.
7. ✅ `spawn mudcrawler -scene x y` with an authored crawler's label coordinates (floor at y=8.81) spawned correctly.
8. ✅ `waxcrawler` and `sewercrawler` spawn and behave like `mudcrawler`, as expected from the shared class/graph. Per prefab they differ only in data: damage element (Mud `Contact`, Wax `Fire`, Sewer `Normal`), contact damage (Sewer 8, others 4), Mud's `enemyAttackAreaLayer`, animator controller (visuals) and per-ID stats from the level's `EnemyStatsImporter`.

The report did not itemise death, sounds or named `spawn clear` per crawler, so those are not claimed separately.

## Limitations

### Crawler placement

Crawlers have a **kinematic** Rigidbody2D, so unlike Fool/WheelCarrier they do not fall. On their first update, native `WaxCrawler.SetPositionAtStart` raycasts only **5 units** down against `BlockLayerMask` and snaps to that floor, which also becomes the `Origin` they return to when submerging. If nothing is found, they stay where they were placed. **User-observed:** `-relative center` crawlers floated midair, both on a ledge and in the mud.

Fix (targets with `SnapToFloor`, currently the crawler family), **for `-relative center` only**: before instantiating, the spawner raycasts up to **30 units** down from the camera centre against the prefab's own `BlockLayerMask` and places the enemy 0.1 above the hit, so the native 5-unit search lands on the same floor. No floor → refused; a point inside terrain → refused with "spawn a little higher". The log line records the floor collider, layer and distance. User-validated in `D01Z01S02`: camera centre 5 units above `GEO_Block` (layer `Floor`), spawned at y=8.1.

`-scene x y` is used **exactly**, like an authored spawn point, with no floor search; the enemy's native floor handling decides where it settles. Reason (user test): authored mud crawlers sit at designer-placed points where no `Floor`-layer collider is below (the mud is not on `BlockLayerMask`), so natively they simply stay at their point. A strict floor search refused those spots, and refused `y` values typed exactly on a floor's top surface. Type the label's coordinates **with decimals**; truncating (e.g. `8` instead of `8.81`) can put the point in the ground.

### Spawn-point coordinates on HP labels

The HP label has a second line: `-scene x y` with the authored spawn point's position (the value used in sync identities), ready for `spawn <target> -scene x y`. Debug instances show `debug spawn`; enemies without a matching authored point show `spawn: no authored point`.

Crawlers also start hidden (sprite off, animator speed 0) and only appear when their sensor wakes them (`Rise()`), which is native behaviour.

Audio parity: native `AudioLoader` also registers the **first** catalog owned by the `WaxCrawler` type for every variant, so debug crawlers get the same catalogs an authored crawler room would.

### General


Explicit coordinates do not copy an authored spawn point's settings (configurator orientation or tuning). Every non-boss enemy prefab uses a **kinematic** Rigidbody2D; whether an enemy settles onto the floor depends on its own code (Fool and WheelCarrier do, crawlers only within 5 units). Targets flagged `SnapToFloor` get the floor search for `-relative center`; it uses the behaviour's `BlockLayerMask`, or the `Floor` layer when that mask is unset (many ground enemies leave it at 0). Prefer known safe positions and avoid spawning on top of another enemy.

## Plan to finish the local spawner

1. **Step 1 — target table, catalog, clear.** Done: catalog, WheelCarrier `-scene` and the main `spawn clear` cases are validated.
2. **Step 2 — crawler family.** Done and user-validated (placement, spawning, shared behaviour).
3. **Step 3 — placement helper.** Done as part of step 2: floor search for `-relative center` on non-falling targets, and `-scene x y` coordinates on HP labels.

## Bulk expansion by tier

The prefab export showed that physics does not separate enemies (all are kinematic). What matters is what an enemy needs from the room. Before the bulk pass, each tier 1 class's decompiled namespace was scanned for scene-object lookups (`FindObject(s)OfType`, `GameObject.Find`, spawn points, waypoints/patrol points, teleport points, PlayMaker, flags). Spawn-point configurators were also checked: `EnemySpawnConfigurator` only sets orientation and calls `ReadSpawnerConfig` (`dontWalk`, float params), overridden by `CauldronNun`, `WheelCarrier`, `RangedBoomerang` and `CrossCrawler`. Without it, defaults apply, as already validated for WheelCarrier.

| Tier | Targets | Status |
| --- | --- | --- |
| **1. Self-contained ground** | `acolyte`, `acolyteb`, `axeroller`, `bellcarrier`, `bishop`, `cowardtrapper`, `crosscrawler`, `drownedcorpse`, `firethrower`, `flagellant`, `flagellantb`, `newflagellant`, `headthrower`, `headthrowerexploding`, `jarthrower`, `jumper`, `jumperb`, `legionary`, `menina`, `nun`, `rangedboomerang`, `rangedboomerangb`, `reek`, `roller`, `runner`, `shieldmaiden`, `viciousdasher`, `walkingtomb` | Added; smoke test in progress (results in the target table). The scan missed scene/level-load dependencies such as `OnPlayerSpawn` and ChimeRinger's trap manager. |
| **2. Flyers / floaters** | BellGhost ×2, ChainedAngel ×2, ChasingHead, ExplodingHead, FlyingPortrait, GhostKnight, LanceAngel, PatrollingFlyingEnemy ×2 (+ `_Cannon`) | Not added. Check patrol routes (`FlyingPatrollingEnemySpawnConfigurator`) and skip floor search. |
| **3. Need room objects** | ChimeRinger (rings the scene `TriggerTrapManager` via `GlobalTrapTriggerer`; NRE in `OnStart` and on every ring without one — user-observed), GoldenCorpse (woken by a scene `GoldenCorpseAwakener`), CauldronNun (uses scene `CauldronTrap`s), MeltedLady / InkLady (needs `MeltedLadyTeleportPoint`s, deactivates without), ReekLeader (needs `ReekSpawnPoint`s), WallEnemy ×6, Swimmers ×2, HomingTurret, ShooterProcessioner ×2 | Not added. One at a time after reading setup code. |
| **4. Excluded** | CollectibleCherubCaptor (progression), Isabel, LionHead, Menina_Prison (scripted Menina variants; their `Menina` class is synced in their own scenes since the Menina handler, untested), Legionary_Special, OldFlagellant (no ID), Demake variants, TrinityMinion, Pontiff husks, bosses | Out of scope. |

`flagellant` and `newflagellant` are two prefabs with the same `EN01` ID and `NewFlagellant` class (life 50 and strength 20 against 100 and 10); both are kept. `flagellantb` and the excluded OldFlagellant use the older `Flagellant` class.

### Tier 1 smoke test

For each target, in a disposable save, offline, on flat ground: `spawn <target> -relative center`.

1. It spawns on the floor (log has `floor=...`), not midair or in a wall.
2. It notices you, moves and attacks.
3. It takes damage and dies (`ENTITY_DEAD`), with sound.
4. No errors or exceptions in the log.

Report per target as pass, or as the first step that failed with its log lines. A failing target is removed or moved to tier 3; it does not block the others.

Sharing the generic wrapper does not prove a prefab is self-contained; that is what the smoke test is for. Multiplayer spawning: see [DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md).

## Files

- `Blasphemous.Multiplayer.Client/SpawnCommand.cs` — console commands, parsing, camera-centre conversion.
- `ProgressSync/DebugEnemySpawner.cs` — target table, lifecycle wrapper, audio registration, debug-instance tracking, multiplayer request/apply.
- `ProgressSync/DebugEnemyRegistry.cs` — server-assigned debug IDs ↔ instances, used by `EnemyDeathSyncManager`.
- `ProgressSync/EnemyPrefabCatalog.cs` — exact prefab resolution, cache, `spawn catalog` listing.
- `ProgressSync/EnemyPrefabProbe.cs` — read-only `spawn probe` diagnostics.
