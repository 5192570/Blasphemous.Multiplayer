using System.Collections.Generic;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.BossFight;
using HarmonyLib;
using Tools.Level.Interactables;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>Which scenes are boss rooms (docs/devdocs/plans/COOP_RULES.md).</summary>
internal static class BossRooms
{
    // Scene -> the flag the game sets once its boss is dead. The scenes are the levels of the game's
    // data that hold a BossFightManager; several flags are NOT named after their arena. A fight in a
    // scene missing here is logged.
    private static readonly Dictionary<string, string> Rooms = new()
    {
        { "D17Z01S11", "D17Z01_BOSSDEAD" },         // Warden of the Silent Sorrow
        { "D01Z04S18", "D01Z06S01_BOSSDEAD" },      // Ten Piedad
        { "D02Z03S20", "D02Z05S01_BOSSDEAD" },      // Our Lady of the Charred Visage
        { "D03BZ01S01", "D03Z04S01_BOSSDEAD" },      // Tres Angustias
        { "D04Z02S22", "D04Z04S01_BOSSDEAD" },      // Melquiades
        { "D05Z02S14", "D05Z01S13_BOSSDEAD" },      // Exposito
        { "D06Z01S25", "D06Z01S25_BOSSDEAD" },      // Crisanta
        { "D07Z01S02", "D07Z01S02_BOSSDEAD" },      // Escribar
        { "D08Z01S01", "D08Z01S01_BOSSDEAD" },      // Esdras
        { "D09Z01S03", "D09Z01S03_BOSSDEAD" },      // Quirce
        { "D20Z02S08", "D20Z02S08_BOSSDEAD" },      // Sierpes
        { "D01BZ08S01", "D01BZ08S01_BOSSDEAD" },    // Isidora
    };

    internal static string CurrentScene => Core.LevelManager.currentLevel?.LevelName;

    /// <summary>A boss room whose boss is alive. A beaten boss's room is an ordinary room.</summary>
    internal static bool IsLive(string scene) =>
        !string.IsNullOrEmpty(scene) && Rooms.TryGetValue(scene, out string flag) && !Core.Events.GetFlag(flag);

    // Bosses whose sync is missing or untested: their door stays shut in co-op, with a message.
    // The setting openClosedBosses opens them for testing.
    private static readonly HashSet<string> Closed = new() { "D01Z04S18" }; // Ten Piedad

    internal static bool IsClosed(string scene) => IsLive(scene) && Closed.Contains(scene) && !Main.Multiplayer.config.openClosedBosses;

    internal static bool IsKnown(string scene) => scene != null && Rooms.ContainsKey(scene);

    internal static bool IsFightRunning()
    {
        foreach (BossFightManager fight in Object.FindObjectsOfType<BossFightManager>())
            if (fight.IsFightStarted) return true;
        return false;
    }
}

[HarmonyPatch(typeof(Door), "EnterDoor")]
internal static class BossRoomDoorPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Door __instance) =>
        CoopDeathAccess.Manager == null || CoopDeathAccess.Manager.AllowDoor(__instance);
}
