using System;
using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Objects an enemy drops (EnemyPropEvent): traps and projectiles. A prop is named by its owner's
/// sync identity and an index the scene host assigns in drop order. The host announces each spawn
/// with its position; any player announces a break, and every other copy breaks the same prop.
/// Op 2 (<see cref="EnemySyncHandler.PropGuarded"/>) is not a prop: a follower's player guarded the
/// enemy's attack, and the authority plays the enemy's reaction (index unused, sent as 1).
/// The owner's handler does the game side (<see cref="EnemySyncHandler.ApplyRemotePropEvent"/>).
/// </summary>
internal static class EnemyPropSync
{
    internal static void Send(Enemy owner, byte op, int index, Vector2 position)
    {
        if (owner == null || !EnemySyncManager.IsConnected || index <= 0) return;
        if (!EnemyDeathSyncManager.TryGetSyncIdentity(owner, out string sceneName, out string ownerId, out int generation)) return;
        if (!SceneAuthorityState.TryGet(sceneName, out string hostName, out long epoch)) return;
        // Spawns are the host's to announce; the server refuses them from anyone else.
        if (op == EnemySyncHandler.PropSpawned && !string.Equals(hostName, Main.Multiplayer.PlayerName, StringComparison.Ordinal)) return;
        Main.Multiplayer.NetworkManager.SendEnemyPropEvent(sceneName, ownerId, generation, epoch, op, index, position);
        if (EnemyDiagnostics.EnablePropDiagnostics)
            SharedDiagnosticLogger.Info($"[PropSync] Sent op={op} owner={ownerId} index={index} position={position}");
    }

    internal static void ApplyRemote(string sourcePlayerName, string sceneName, string ownerId, int generation, byte op, int index, Vector2 position)
    {
        if (Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName) return;
        if (!EnemyDeathSyncManager.TryResolveSyncEnemy(sceneName, ownerId, out Enemy owner) ||
            !EnemyDeathSyncManager.TryGetSyncIdentity(owner, out string _, out string _, out int localGeneration) ||
            localGeneration != generation || !EnemySyncManager.TryGetHandler(owner, out EnemySyncHandler handler))
        {
            SharedDiagnosticLogger.Warn($"[PropSync] Dropped op={op} index={index}: owner={ownerId} not found here, source={sourcePlayerName}");
            return;
        }
        if (EnemyDiagnostics.EnablePropDiagnostics)
            SharedDiagnosticLogger.Info($"[PropSync] Received op={op} owner={ownerId} index={index} from {sourcePlayerName}");
        handler.ApplyRemotePropEvent(op, index, position, sourcePlayerName);
    }
}
