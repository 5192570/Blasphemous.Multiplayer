# Debug enemy spawning

## Status

Offline (single-player) debug tool for testing ordinary enemies without needing progression-gated rooms.

| Target | Prefab / ID | Status |
| --- | --- | --- |
| `fool` | `Fool` / `EV11` | User-validated (both placement forms) |
| `wheelcarrier` | `WheelCarrier` / `EV10` | User/log-validated, both placement forms |
| `waxcrawler`, `mudcrawler`, `sewercrawler` | `WaxCrawler` / `EN06`, `MudCrawler` / `EV08`, `SewerCrawler` / `EV12` | Step 2: user-validated — both placement forms (MudCrawler), all three spawn and behave alike |
| `spawn catalog` | — | User-validated: 82 loaded prefabs, targets and sync flags correct |
| `spawn clear` | — | User/log-validated (live, mixed live/dead, authored enemies untouched, HP labels removed) |

It uses the installed game's real prefabs and FMOD catalogs. It does not bundle extracted assets, load donor scenes or parse `sharedassets*.assets` / `resources.assets`. Spawning refuses to run while connected to a server.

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


Camera centre and explicit coordinates are only coordinate sources. They can land midair or inside terrain and do not copy an authored spawn point's settings. There is no offset, ground snap or terrain correction; so far gravity has carried enemies to valid ground. Prefer known safe positions and avoid spawning on top of another enemy.

## Plan to finish the local spawner

1. **Step 1 — target table, catalog, clear.** Done: catalog, WheelCarrier `-scene` and the main `spawn clear` cases are validated.
2. **Step 2 — crawler family.** Done and user-validated (placement, spawning, shared behaviour).
3. **Step 3 — placement helper.** Done as part of step 2: floor search for `-relative center` on non-falling targets, and `-scene x y` coordinates on HP labels.

Further non-boss enemies follow the same one-at-a-time pattern; sharing the generic wrapper does not prove a prefab is self-contained. Multiplayer spawning is a separate design task (see [ENEMY_SYNC.md](ENEMY_SYNC.md#future-work-multiplayer-debug-spawning)).

## Files

- `Blasphemous.Multiplayer.Client/SpawnCommand.cs` — console commands, parsing, camera-centre conversion.
- `ProgressSync/DebugEnemySpawner.cs` — target table, offline guard, lifecycle wrapper, audio registration, debug-instance tracking.
- `ProgressSync/EnemyPrefabCatalog.cs` — exact prefab resolution, cache, `spawn catalog` listing.
- `ProgressSync/EnemyPrefabProbe.cs` — read-only `spawn probe` diagnostics.
