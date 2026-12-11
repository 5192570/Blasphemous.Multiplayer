using Blasphemous.ModdingAPI;
using Framework.Audio;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Framework.IA;
using Gameplay.GameControllers.Entities;
using System;
using System.Collections.Generic;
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

        internal Target(string command, string prefabName, string enemyId)
        {
            Command = command;
            PrefabName = prefabName;
            EnemyId = enemyId;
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
        // not fall, but snap to floor (BlockLayerMask) found within 5 units below on first update.
        new Target("waxcrawler", "WaxCrawler", "EN06"),
        new Target("mudcrawler", "MudCrawler", "EV08"),
        new Target("sewercrawler", "SewerCrawler", "EV12"),
    };

    // Instances created by this spawner, so `spawn clear` never touches authored enemies.
    private static readonly List<GameObject> Spawned = new List<GameObject>();

    internal static bool TrySpawn(Target target, Vector3 position, out string message)
    {
        bool spawned = TrySpawn(target.PrefabName, target.EnemyId, position, out message, out GameObject instance);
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

    private static bool TrySpawn(string prefabName, string enemyId, Vector3 position, out string message, out GameObject spawned)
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
            ModLog.Info($"[DebugEnemySpawner] {message} prefabInstance={prefab.GetInstanceID()}, enemyInstance={enemy.GetInstanceID()}, enemyType={enemyType.Name}, audioCatalogs={audioCatalogs}");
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
