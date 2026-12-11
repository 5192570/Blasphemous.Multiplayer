using System;
using System.Collections.Generic;
using Gameplay.GameControllers.Entities;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Sync identities for debug-spawned enemies, which have no authored spawn point.
/// IDs are assigned by the server (<c>DEBUG|&lt;sequence&gt;|&lt;target&gt;</c>) and are never reused in a
/// session, so the existing enemy packets can carry them in place of a spawn-point ID.
/// </summary>
internal static class DebugEnemyRegistry
{
    internal const string IdPrefix = "DEBUG|";

    private sealed class Entry
    {
        internal readonly string SceneName;
        internal readonly Enemy Enemy;

        internal Entry(string sceneName, Enemy enemy)
        {
            SceneName = sceneName;
            Enemy = enemy;
        }
    }

    private static readonly Dictionary<string, Entry> ById = new Dictionary<string, Entry>();
    private static readonly Dictionary<int, string> IdByInstance = new Dictionary<int, string>();

    internal static bool IsDebugId(string id)
    {
        return id != null && id.StartsWith(IdPrefix, StringComparison.Ordinal);
    }

    internal static void Register(string sceneName, string id, Enemy enemy)
    {
        if (string.IsNullOrEmpty(sceneName) || !IsDebugId(id) || enemy == null) return;
        Prune();
        ById[id] = new Entry(sceneName, enemy);
        IdByInstance[enemy.GetInstanceID()] = id;
    }

    internal static bool TryGetId(string sceneName, Enemy enemy, out string id)
    {
        id = null;
        if (enemy == null || IdByInstance.Count == 0 ||
            !IdByInstance.TryGetValue(enemy.GetInstanceID(), out string found) ||
            !ById.TryGetValue(found, out Entry entry) || entry.SceneName != sceneName)
            return false;
        id = found;
        return true;
    }

    /// <summary>False when the ID is unknown, belongs to another scene, or its enemy is destroyed.</summary>
    internal static bool TryGetEnemy(string sceneName, string id, out Enemy enemy)
    {
        enemy = null;
        if (!IsDebugId(id) || !ById.TryGetValue(id, out Entry entry) || entry.SceneName != sceneName || entry.Enemy == null)
            return false;
        enemy = entry.Enemy;
        return true;
    }

    internal static void Clear()
    {
        ById.Clear();
        IdByInstance.Clear();
    }

    private static void Prune()
    {
        var dead = new List<string>();
        foreach (KeyValuePair<string, Entry> pair in ById)
            if (pair.Value.Enemy == null) dead.Add(pair.Key);
        foreach (string id in dead) ById.Remove(id);

        var deadInstances = new List<int>();
        foreach (KeyValuePair<int, string> pair in IdByInstance)
            if (!ById.ContainsKey(pair.Value)) deadInstances.Add(pair.Key);
        foreach (int instance in deadInstances) IdByInstance.Remove(instance);
    }
}
