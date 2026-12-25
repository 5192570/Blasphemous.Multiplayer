using Framework.Managers;
using FMODUnity;
using HarmonyLib;

namespace Blasphemous.Multiplayer.Client;

/// <summary>
/// With another player connected, no menu or popup stops time: a paused game stops publishing its
/// enemies, so the host could freeze them on every other screen. The game still counts as paused
/// (IsPaused), which keeps input blocking, menus and the map marks as they are; ResumeGame restores
/// the normal scale as before.
/// </summary>
[HarmonyPatch(typeof(LogicManager), nameof(LogicManager.PauseGame))]
internal static class CoopNoPausePatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        if (!IsPlayingTogether() || Core.Logic.CurrentLevelConfig == null) return;
        Core.Logic.CurrentLevelConfig.TimeScale = 1f;
        RuntimeManager.GetBus("bus:/ALLSFX/SFX").setPaused(false);
    }

    private static bool IsPlayingTogether()
    {
        return Main.Multiplayer != null && Main.Multiplayer.NetworkManager != null && Main.Multiplayer.NetworkManager.IsConnected &&
            Main.Multiplayer.OtherPlayerManager != null && Main.Multiplayer.OtherPlayerManager.AllConnectedPlayers.Count > 0;
    }
}
