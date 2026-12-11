# Debug enemy spawning

## Status

Offline (single-player) debug tool for testing ordinary enemies without needing progression-gated rooms.

| Target | Prefab / ID | Status |
| --- | --- | --- |
| `fool` | `Fool` / `EV11` | User-validated (both placement forms) |
| `wheelcarrier` | `WheelCarrier` / `EV10` | User/log-validated, both placement forms |
| `spawn catalog` | — | User-validated: 82 loaded prefabs, targets and sync flags correct |
| `spawn clear` | — | User/log-validated for live and mixed live/dead cases; edge cases 6–8 not explicitly reported |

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
6. In a room with authored enemies, only debug enemies disappear.
7. `spawn clear` with nothing spawned reports none remain; after a room change it reports 0 without errors.
8. HP labels disappear with cleared enemies; no NullReference errors.

## Limitations

Camera centre and explicit coordinates are only coordinate sources. They can land midair or inside terrain and do not copy an authored spawn point's settings. There is no offset, ground snap or terrain correction; so far gravity has carried enemies to valid ground. Prefer known safe positions and avoid spawning on top of another enemy.

## Plan to finish the local spawner

1. **Step 1 — target table, catalog, clear.** Done: catalog, WheelCarrier `-scene` and the main `spawn clear` cases are validated.
2. **Step 2 — crawlers.** Using catalog output, add `WaxCrawler`, `MudCrawler`, `SewerCrawler` one at a time. They wake via hearing sensor and `Rise()`, so checks include emergence and submerging, not just grounding.
3. **Step 3 — optional placement helper** (ground snap), only if bad placement proves annoying.

Further non-boss enemies follow the same one-at-a-time pattern; sharing the generic wrapper does not prove a prefab is self-contained. Multiplayer spawning is a separate design task (see [ENEMY_SYNC.md](ENEMY_SYNC.md#future-work-multiplayer-debug-spawning)).

## Files

- `Blasphemous.Multiplayer.Client/SpawnCommand.cs` — console commands, parsing, camera-centre conversion.
- `ProgressSync/DebugEnemySpawner.cs` — target table, offline guard, lifecycle wrapper, audio registration, debug-instance tracking.
- `ProgressSync/EnemyPrefabCatalog.cs` — exact prefab resolution, cache, `spawn catalog` listing.
- `ProgressSync/EnemyPrefabProbe.cs` — read-only `spawn probe` diagnostics.
