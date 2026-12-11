using Blasphemous.ModdingAPI;
using Framework.Audio;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Framework.IA;
using Gameplay.GameControllers.Entities;
using System;
using System.Collections.Generic;
using System.Globalization;
using Tools.Level.Layout;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Single-player debug instantiation that deliberately stays outside the authored spawn-point lifecycle.
/// </summary>
internal static class DebugEnemySpawner
{
    /// <summary>An explicitly registered debug spawn target: exact prefab name plus enemy ID.</summary>
    internal sealed class Target
    {
        internal readonly string Command;
        internal readonly string PrefabName;
        internal readonly string EnemyId;
        // Place on the floor below the requested point before spawning (for enemies that do not fall).
        internal readonly bool SnapToFloor;

        internal Target(string command, string prefabName, string enemyId, bool snapToFloor = false)
        {
            Command = command;
            PrefabName = prefabName;
            EnemyId = enemyId;
            SnapToFloor = snapToFloor;
        }
    }

    /// <summary>
    /// The only place that decides which enemies can be debug spawned. Add one row per
    /// target after its exact prefab/ID pair has been confirmed (see <c>spawn catalog</c>)
    /// and its focused runtime checks have been agreed.
    /// </summary>
    internal static readonly Target[] Targets =
    {
        new Target("fool", "Fool", "EV11"),
        new Target("wheelcarrier", "WheelCarrier", "EV10"),
        // Crawler family: one WaxCrawler class, WaxCrawlerBT graph and sensor/attack set; the
        // variants differ only in animator controller and damage data. Kinematic bodies: they do
        // not fall, and native SetPositionAtStart only searches 5 units down for the floor, so the
        // spawner finds the floor first (see SnapToFloor).
        new Target("waxcrawler", "WaxCrawler", "EN06", true),
        new Target("mudcrawler", "MudCrawler", "EV08", true),
        new Target("sewercrawler", "SewerCrawler", "EV12", true),

        // Tier 1 bulk pass: ground enemies whose code was scanned for room dependencies (scene
        // object lookups, spawn points, teleport/trap/awakener objects) and showed none. Spawn-point
        // configurators only pass optional tuning (dontWalk, float params); defaults apply here.
        // Each row is untested until its smoke test passes; see DEBUG_ENEMY_SPAWNING.md.
        new Target("acolyte", "Acolyte", "EN02", true),
        new Target("acolyteb", "AcolyteVariant_B", "EV02", true),
        new Target("axeroller", "AxeRoller", "EN201", true),
        new Target("bellcarrier", "Bell Carrier", "EN03", true),
        new Target("bishop", "Bishop", "EN14", true),
        new Target("chimeringer", "ChimeRinger", "EV13", true),
        new Target("cowardtrapper", "CowardTrapper", "EN29", true),
        new Target("crosscrawler", "CrossCrawler", "EN13", true),
        new Target("drownedcorpse", "DrownedCorpse", "EN203", true),
        new Target("firethrower", "Firethrower", "EN21", true),
        new Target("flagellant", "Flagellant", "EN01", true),
        new Target("flagellantb", "FlagellantVariant_B", "EV01", true),
        new Target("newflagellant", "NewFlagellant", "EN01", true),
        new Target("headthrower", "HeadThrower", "EN09", true),
        new Target("headthrowerexploding", "HeadThrower_Exploding", "EN09", true),
        new Target("jarthrower", "JarThrower", "EN32", true),
        new Target("jumper", "Jumper", "EN22", true),
        new Target("jumperb", "JumperVariant", "EV24", true),
        new Target("legionary", "Legionary", "EN34", true),
        new Target("menina", "Menina", "EN15", true),
        new Target("nun", "Nun", "EN12", true),
        new Target("rangedboomerang", "RangedBoomerang", "EN17", true),
        new Target("rangedboomerangb", "RangedBoomerang_Var", "EV22", true),
        new Target("reek", "Reek", "EN08", true),
        new Target("roller", "Roller", "EN20", true),
        new Target("runner", "Runner", "EN33", true),
        new Target("shieldmaiden", "ShieldMaiden", "EN24", true),
        new Target("viciousdasher", "ViciousDasher", "EN26", true),
        new Target("walkingtomb", "WalkingTomb_King", "EV21", true),
    };

    // How far below the requested point to look for a floor, and how high above it to place the
    // enemy so the native 5-unit search finds the same floor at once.
    private const float FloorSearchDistance = 30f;
    private const float FloorClearance = 0.1f;

    // Instances created by this spawner, so `spawn clear` never touches authored enemies.
    private static readonly List<GameObject> Spawned = new List<GameObject>();

    /// <param name="findFloor">
    /// True for approximate placement (camera centre). Explicit coordinates are used exactly, like an
    /// authored spawn point, so the enemy's own native floor handling decides where it settles.
    /// </param>
    internal static bool TrySpawn(Target target, Vector3 position, bool findFloor, out string message)
    {
        bool snap = target.SnapToFloor && findFloor;
        bool spawned = TrySpawn(target.PrefabName, target.EnemyId, snap, position, out message, out GameObject instance);
        if (spawned)
        {
            Spawned.RemoveAll(existing => existing == null);
            Spawned.Add(instance);
        }
        return spawned;
    }

    /// <summary>
    /// Destroys every remaining debug instance object, including a lingering corpse. This is a removal, not a kill: no death,
    /// reward or bestiary events fire. Instances from earlier rooms are already gone.
    /// </summary>
    internal static int ClearSpawned()
    {
        var names = new List<string>();
        foreach (GameObject instance in Spawned)
        {
            if (instance == null) continue;
            names.Add(instance.name);
            UnityEngine.Object.Destroy(instance);
        }
        Spawned.Clear();
        int cleared = names.Count;
        ModLog.Info($"[DebugEnemySpawner] Cleared {cleared} debug enemy instance(s): {(cleared == 0 ? "<none>" : string.Join(", ", names.ToArray()))}");
        return cleared;
    }

    private static bool TrySpawn(string prefabName, string enemyId, bool snapToFloor, Vector3 position, out string message, out GameObject spawned)
    {
        spawned = null;
        if (Main.Multiplayer.NetworkManager != null && Main.Multiplayer.NetworkManager.IsConnected)
        {
            message = "Debug enemy spawning is currently single-player only. Disconnect before using spawn.";
            return false;
        }

        if (!Main.Multiplayer.CurrentlyInLevel || Core.Logic.Penitent == null || Core.Logic.CurrentLevelConfig == null)
        {
            message = "Debug enemy spawning requires an active gameplay scene.";
            return false;
        }

        if (float.IsNaN(position.x) || float.IsNaN(position.y) || float.IsNaN(position.z) ||
            float.IsInfinity(position.x) || float.IsInfinity(position.y) || float.IsInfinity(position.z))
        {
            message = "Spawn coordinates must be finite numbers.";
            return false;
        }

        if (!EnemyPrefabCatalog.TryGetPrefab(prefabName, enemyId, out GameObject prefab))
        {
            message = $"The {prefabName} prefab ({enemyId}) is not available in the loaded game assets.";
            return false;
        }

        position.z = 0f;
        GameObject instance = null;

        try
        {
            LevelInitializer currentLevel = Core.Logic.CurrentLevelConfig;
            Enemy prefabEnemy = FindEnemy(prefab, enemyId);
            Type enemyType = prefabEnemy.GetType();

            string floorInfo = snapToFloor ? null : "not searched";
            if (snapToFloor && !TrySnapToFloor(prefabEnemy, prefabName, ref position, out floorInfo, out message))
                return false;

            int audioCatalogs = RegisterAudioCatalogs(enemyType);

            instance = UnityEngine.Object.Instantiate(prefab, position, Quaternion.identity);
            instance.transform.parent = currentLevel.transform;

            Enemy enemy = FindEnemy(instance, enemyId);
            if (enemy == null)
            {
                UnityEngine.Object.Destroy(instance);
                message = $"The selected {prefabName} prefab did not contain its expected {enemyId} component.";
                return false;
            }

            EnemyBehaviour behaviour = enemy.GetComponentInChildren<EnemyBehaviour>(true);
            if (behaviour != null) behaviour.EnableBehaviourOnLoad = true;

            // Match the useful initialization from EnemySpawnPoint.CreateEnemy without creating
            // a spawn point, assigning an authored identity, or subscribing spawn/death events.
            currentLevel.EnemyStatsImporter?.SetEnemyStats(enemy);
            instance.name = $"Debug{prefabName}_{instance.GetInstanceID()}";

            string sceneName = Core.LevelManager.currentLevel == null ? currentLevel.name : Core.LevelManager.currentLevel.LevelName;
            message = $"Spawned debug {prefabName} at {enemy.transform.position} in {sceneName}.";
            spawned = instance;
            ModLog.Info($"[DebugEnemySpawner] {message} prefabInstance={prefab.GetInstanceID()}, enemyInstance={enemy.GetInstanceID()}, enemyType={enemyType.Name}, audioCatalogs={audioCatalogs}, floor={floorInfo}");
            return true;
        }
        catch (Exception ex)
        {
            if (instance != null) UnityEngine.Object.Destroy(instance);
            ModLog.Error($"[DebugEnemySpawner] Failed to instantiate {prefabName} ({enemyId}): {ex}");
            message = $"Failed to spawn the debug {prefabName}. See the mod log for details.";
            return false;
        }
    }

    private static bool TrySnapToFloor(Enemy prefabEnemy, string prefabName, ref Vector3 position, out string floorInfo, out string message)
    {
        floorInfo = null;
        message = null;

        EnemyBehaviour behaviour = prefabEnemy.GetComponentInChildren<EnemyBehaviour>(true);
        if (behaviour == null)
        {
            message = $"The {prefabName} prefab has no behaviour to read its floor layers from.";
            return false;
        }

        // Same layers the enemy's own floor search uses. Many ground enemies leave BlockLayerMask
        // unset because they find the floor another way; fall back to the Floor layer for those.
        int mask = behaviour.BlockLayerMask.value;
        if (mask == 0) mask = LayerMask.GetMask("Floor");
        if (mask == 0)
        {
            floorInfo = "skipped (no floor layer known)";
            return true;
        }

        RaycastHit2D hit = Physics2D.Raycast(position, Vector2.down, FloorSearchDistance, mask);
        if (hit.collider == null)
        {
            message = $"No floor found within {FloorSearchDistance:0} units below {position}. Spawn {prefabName} over solid ground.";
            ModLog.Info($"[DebugEnemySpawner] Floor search failed for {prefabName} at {position}, mask={mask}");
            return false;
        }
        if (hit.distance <= 0f)
        {
            message = $"The point {position} is inside terrain ({hit.collider.name}). Spawn {prefabName} a little higher.";
            ModLog.Info($"[DebugEnemySpawner] Floor search started inside {hit.collider.name} (layer {LayerMask.LayerToName(hit.collider.gameObject.layer)}) for {prefabName} at {position}");
            return false;
        }

        floorInfo = string.Format(CultureInfo.InvariantCulture, "{0} (layer {1}) {2:0.##} below at y={3:0.##}",
            hit.collider.name, LayerMask.LayerToName(hit.collider.gameObject.layer), hit.distance, hit.point.y);
        position.y = hit.point.y + FloorClearance;
        return true;
    }

    private static Enemy FindEnemy(GameObject root, string enemyId)
    {
        foreach (Enemy enemy in root.GetComponentsInChildren<Enemy>(true))
        {
            if (enemy != null && string.Equals(enemy.Id, enemyId, StringComparison.Ordinal)) return enemy;
        }
        return null;
    }

    private static int RegisterAudioCatalogs(Type enemyType)
    {
        if (Core.Audio.EnemiesAudioCatalogs == null) return 0;

        // Scene AudioLoader discovers this catalog from authored spawn points. Reproduce its
        // exact-type selection for this debug enemy without modifying the scene or its loader.
        foreach (FMODAudioCatalog catalog in Core.Audio.EnemiesAudioCatalogs)
        {
            if (catalog == null || catalog.Owner == null || catalog.Owner.GetType() != enemyType) continue;

            Core.Audio.RegisterCatalog(catalog);
            int registered = 1;
            if (catalog.HasAssociatedCatalog && catalog.AssociatedCatalog != null)
            {
                Core.Audio.RegisterCatalog(catalog.AssociatedCatalog);
                registered++;
            }
            return registered;
        }

        ModLog.Warn($"[DebugEnemySpawner] No loaded FMOD catalog is owned by {enemyType.Name}.");
        return 0;
    }
}
