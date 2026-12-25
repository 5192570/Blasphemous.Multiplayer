using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Framework.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using Tools.Level.Layout;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Which enemies of a room are dead. Each game keeps its own list, and a game that restarted, rejoined or
/// had its own game over starts an empty one: its copy of an enemy the host already killed would stand
/// there unmoved, and an enemy that is back for the host would be missing. So whenever a player enters the
/// host's room, the host sends that player its list, and the newcomer's room is made to match.
/// </summary>
internal static class EnemyRosterSync
{
    internal readonly struct Entry
    {
        internal readonly string SpawnPointId;
        internal readonly int Generation;
        internal readonly bool Alive;

        internal Entry(string spawnPointId, int generation, bool alive)
        {
            SpawnPointId = spawnPointId;
            Generation = generation;
            Alive = alive;
        }
    }

    // Resolved on first use, so a missing field costs this feature only.
    private static class Spawner
    {
        internal static readonly AccessTools.FieldRef<EnemySpawner, List<Vector3>> Consumed =
            AccessTools.FieldRefAccess<EnemySpawner, List<Vector3>>("consumedSpawns");
    }

    /// <summary>Host: another player has just entered a room.</summary>
    internal static void OnPlayerEntered(string playerName, string sceneName)
    {
        if (!EnemySyncManager.IsConnected || Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName ||
            !SceneAuthorityState.TryGet(sceneName, out string hostName, out long epoch) || hostName != Main.Multiplayer.PlayerName) return;

        List<Entry> entries = new List<Entry>();
        foreach (EnemySpawnPoint point in Object.FindObjectsOfType<EnemySpawnPoint>())
        {
            Enemy enemy = point.SpawnedEnemy;
            bool alive = enemy != null && !enemy.Status.Dead;
            // Neither alive nor killed: the room holds it back, and does the same for the newcomer.
            if (!alive && (point.HasEnemySpawned || !Core.Logic.EnemySpawner.IsSpawnerConsumed(point))) continue;
            // The death of an enemy without sync is each player's own.
            if (!alive) enemy = point.SelectedEnemy == null ? null : point.SelectedEnemy.GetComponentInChildren<Enemy>(true);
            if (!EnemySyncManager.Supports(enemy)) continue;

            string id = EnemyDeathSyncManager.BuildSpawnPointId(point);
            if (!EnemyDeathSyncManager.TryFindSpawnPoint(sceneName, id, out EnemySpawnPoint _)) continue;
            entries.Add(new Entry(id, EnemyDeathSyncManager.GetGeneration(sceneName, id), alive));
        }
        if (entries.Count == 0) return;
        Main.Multiplayer.NetworkManager.SendEnemyRoster(playerName, sceneName, epoch, entries);
        SharedDiagnosticLogger.Info($"[EnemyRoster] Sent {entries.Count} enemies of {sceneName} to {playerName}, epoch={epoch}");
    }

    /// <summary>Newcomer: makes this room match the host's.</summary>
    internal static void Apply(string sourcePlayerName, string sceneName, long epoch, List<Entry> entries)
    {
        if (Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName ||
            !SceneAuthorityState.TryGet(sceneName, out string hostName, out long currentEpoch) || currentEpoch != epoch ||
            hostName != sourcePlayerName || hostName == Main.Multiplayer.PlayerName) return;

        int removed = 0, restored = 0;
        foreach (Entry entry in entries)
        {
            if (!EnemyDeathSyncManager.TryFindSpawnPoint(sceneName, entry.SpawnPointId, out EnemySpawnPoint point)) continue;
            int generation = EnemyDeathSyncManager.GetGeneration(sceneName, entry.SpawnPointId);
            if (generation != entry.Generation)
            {
                SharedDiagnosticLogger.Warn($"[EnemyRoster] Skipped {entry.SpawnPointId}: host generation={entry.Generation}, local generation={generation}");
                continue;
            }

            Enemy enemy = point.SpawnedEnemy;
            bool alive = enemy != null && !enemy.Status.Dead;
            if (alive == entry.Alive) continue;
            if (entry.Alive)
            {
                EnemyDeathSyncManager.ForgetPendingDeath(sceneName, entry.SpawnPointId);
                Spawner.Consumed(Core.Logic.EnemySpawner).Remove(point.transform.position);
                point.CreateEnemy();
                restored++;
            }
            else
            {
                if (alive) EnemyDeathSyncManager.ApplyNativeRemoteDeath(sceneName, entry.SpawnPointId, generation, enemy);
                else Core.Logic.EnemySpawner.AddConsumedSpawner(point);
                removed++;
            }
        }
        SharedDiagnosticLogger.Info($"[EnemyRoster] Matched {sceneName} to {sourcePlayerName}: enemies={entries.Count}, removed={removed}, restored={restored}");
    }
}
