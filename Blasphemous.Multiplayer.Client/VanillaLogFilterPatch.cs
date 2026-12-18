using HarmonyLib;
using UnityEngine;
using GameLog = Framework.FrameworkCore.Log;

namespace Blasphemous.Multiplayer.Client;

/// <summary>
/// Drops the game's own input-blocker traces ("[TRACE][INPUT] The input blocker ... has been
/// enabled/disabled"): every parry, attack, menu and cutscene logs a pair, and they carry nothing for
/// multiplayer debugging. Other trace modules (the audio hit line among them) are kept.
/// </summary>
[HarmonyPatch(typeof(GameLog), nameof(GameLog.Trace), typeof(string), typeof(string), typeof(Object))]
internal static class VanillaInputTraceFilterPatch
{
    [HarmonyPrefix]
    private static bool Prefix(string module) =>
        !string.Equals(module, "Input", System.StringComparison.OrdinalIgnoreCase);
}
