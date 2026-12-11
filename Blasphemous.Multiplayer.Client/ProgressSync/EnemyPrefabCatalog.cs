using Blasphemous.ModdingAPI;
using Gameplay.GameControllers.Entities;
using System;
using System.Collections.Generic;
using Tools.Level.Layout;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Resolves explicitly registered enemy prefabs from Unity objects that are already loaded.
/// No SerializedFile or scene loading is performed here.
/// </summary>
internal static class EnemyPrefabCatalog
{
    private static readonly Dictionary<string, GameObject> Cache = new Dictionary<string, GameObject>();

    internal static bool TryGetPrefab(string prefabName, string enemyId, out GameObject prefab)
    {
        string key = prefabName + "|" + enemyId;
        if (Cache.TryGetValue(key, out prefab) && Matches(prefab, prefabName, enemyId)) return true;

        Cache.Remove(key);

        foreach (PreloadReferenceScriptableAsset catalog in Resources.FindObjectsOfTypeAll<PreloadReferenceScriptableAsset>())
        {
            if (catalog == null || catalog.enemyPrefabs == null) continue;

            foreach (GameObject candidate in catalog.enemyPrefabs)
            {
                if (UseCandidate(candidate, prefabName, enemyId, key, out prefab)) return true;
            }
        }

        foreach (Enemy enemy in Resources.FindObjectsOfTypeAll<Enemy>())
        {
            if (enemy == null) continue;
            if (UseCandidate(enemy.gameObject, prefabName, enemyId, key, out prefab)) return true;
        }

        foreach (EnemySpawnPoint point in UnityEngine.Object.FindObjectsOfType<EnemySpawnPoint>())
        {
            if (point == null) continue;
            if (UseCandidate(point.SelectedEnemy, prefabName, enemyId, key, out prefab)) return true;
        }

        prefab = null;
        return false;
    }

    /// <summary>
    /// Read-only listing of every loaded enemy prefab asset, so new debug targets can be chosen
    /// from real prefab name/ID pairs. Nothing is instantiated, cached or modified.
    /// </summary>
    internal static void Describe(Action<string> write)
    {
        var seen = new HashSet<int>();
        var lines = new List<string>();

        foreach (PreloadReferenceScriptableAsset catalog in Resources.FindObjectsOfTypeAll<PreloadReferenceScriptableAsset>())
        {
            if (catalog == null || catalog.enemyPrefabs == null) continue;
            foreach (GameObject candidate in catalog.enemyPrefabs) AddLine(candidate, "preload", seen, lines);
        }

        foreach (Enemy enemy in Resources.FindObjectsOfTypeAll<Enemy>())
        {
            if (enemy == null) continue;
            AddLine(enemy.transform.root.gameObject, "loaded", seen, lines);
        }

        lines.Sort(StringComparer.OrdinalIgnoreCase);
        string summary = $"Enemy prefab catalog: {lines.Count} loaded prefab(s). Format: prefab | id | type | source | synced | spawnTarget";
        write(summary);
        ModLog.Info($"[EnemyPrefabCatalog] {summary}");
        foreach (string line in lines)
        {
            write(line);
            ModLog.Info($"[EnemyPrefabCatalog] {line}");
        }
    }

    private static void AddLine(GameObject prefab, string source, HashSet<int> seen, List<string> lines)
    {
        if (prefab == null || !string.IsNullOrEmpty(prefab.scene.name) || !seen.Add(prefab.GetInstanceID())) return;

        foreach (Enemy enemy in prefab.GetComponentsInChildren<Enemy>(true))
        {
            if (enemy == null) continue;
            string target = FindTargetCommand(prefab.name, enemy.Id) ?? "-";
            bool synced = EnemySyncManager.Supports(enemy);
            lines.Add($"{prefab.name} | {enemy.Id} | {enemy.GetType().Name} | {source} | {(synced ? "yes" : "no")} | {target}");
        }
    }

    private static string FindTargetCommand(string prefabName, string enemyId)
    {
        foreach (DebugEnemySpawner.Target target in DebugEnemySpawner.Targets)
        {
            if (string.Equals(target.PrefabName, prefabName, StringComparison.Ordinal) &&
                string.Equals(target.EnemyId, enemyId, StringComparison.Ordinal)) return target.Command;
        }
        return null;
    }

    private static bool UseCandidate(GameObject candidate, string prefabName, string enemyId, string key, out GameObject prefab)
    {
        if (!Matches(candidate, prefabName, enemyId))
        {
            prefab = null;
            return false;
        }

        Cache[key] = candidate;
        prefab = candidate;
        return true;
    }

    private static bool Matches(GameObject candidate, string prefabName, string enemyId)
    {
        if (candidate == null || !string.Equals(candidate.name, prefabName, StringComparison.Ordinal) ||
            !string.IsNullOrEmpty(candidate.scene.name)) return false;

        foreach (Enemy enemy in candidate.GetComponentsInChildren<Enemy>(true))
        {
            if (enemy != null && string.Equals(enemy.Id, enemyId, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
