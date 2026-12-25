using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Framework.IA;
using HarmonyLib;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Applies the native enemy respawn operation on the remote client after a Prie Dieu is used.
/// </summary>
public static class WorldResetManager
{
    private static bool _applyingRemoteReset;

    public static bool IsApplyingRemoteReset => _applyingRemoteReset;

    public static void ApplyRemoteReset(string sceneName)
    {
        if (_applyingRemoteReset || string.IsNullOrEmpty(sceneName))
            return;

        if (Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName)
            return;

        _applyingRemoteReset = true;
        try
        {
            ModLog.Info($"Applying shared Prie Dieu enemy reset in {sceneName}");
            Core.Logic.EnemySpawner.RespawnDeadEnemies();

            // The resting player's PrieDieu.OnUse ends with Core.Logic.UsePrieDieu() and
            // BreakableManager.Reset(). Its only listeners are the scene's BreakableObjects,
            // which Restore() themselves, so replaying both restores the decor breakables here too.
            Core.Logic.UsePrieDieu();
            Core.Logic.BreakableManager.Reset();
        }
        finally
        {
            _applyingRemoteReset = false;
        }
    }
}

[HarmonyPatch(typeof(EnemySpawner), "RespawnDeadEnemies")]
internal static class RespawnDeadEnemiesSync_Patch
{
    public static void Prefix()
    {
        // RespawnDeadEnemies is the game's intentional global spawn reset. Pending remote
        // deaths for this scene must not suppress the enemies that this reset recreates.
        EnemyDeathSyncManager.ClearPendingDeathsForWorldReset();
    }

    public static void Postfix()
    {
        // A reset received from the peer must never be broadcast back to them.
        if (WorldResetManager.IsApplyingRemoteReset)
            return;

        if (!Main.Multiplayer.NetworkManager.IsConnected)
            return;

        Main.Multiplayer.NetworkManager.SendWorldReset();
        ModLog.Info("Sent shared Prie Dieu enemy reset");
    }
}

/// <summary>
/// A game over (and loading a save) also forgets which enemies were killed, without going through
/// RespawnDeadEnemies. Deaths another player reported from other rooms are forgotten with them; otherwise
/// those enemies would stay away on this screen only. Getting up from a co-op death does not come here.
/// </summary>
[HarmonyPatch(typeof(EnemySpawner), nameof(EnemySpawner.Reset))]
internal static class EnemySpawnerResetSync_Patch
{
    [HarmonyPostfix]
    private static void Postfix() => EnemyDeathSyncManager.ClearPendingDeathsForWorldReset();
}
