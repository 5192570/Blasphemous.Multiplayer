using System.Collections.Generic;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.BossFight;
using Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua;
using HarmonyLib;
using Tools.Level.Interactables;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>Which scenes are boss rooms (docs/devdocs/plans/COOP_RULES.md).</summary>
internal static class BossRooms
{
    // Scene -> the flag the game sets once its boss is dead. The scenes are the levels of the game's
    // data that hold a BossFightManager, and Perpetva's room; several flags are NOT named after their
    // arena. A fight in a scene missing here is logged. The Amanecidas' and Confessors' arenas are in
    // BossPortals: no door leads there.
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
        { "D07Z01S05", "D07Z01S02_BOSSDEAD" },      // The Last Son: Escribar's death leads here, no door does
        { "D08Z01S01", "D08Z01S01_BOSSDEAD" },      // Esdras
        { "D09Z01S03", "D09Z01S03_BOSSDEAD" },      // Quirce
        { "D20Z02S08", "D20Z02S08_BOSSDEAD" },      // Sierpes
        { "D01BZ08S01", "D01BZ08S01_BOSSDEAD" },    // Isidora
        { LaudesScene, "SANTOS_LAUDES_DEFEATED" },
        { PerpetvaScene, "BROTHERS_EVENTPERPETVA_COMPLETED" }, // set whether she is beaten or wins
    };

    private const string LaudesScene = "D08Z03S03";
    private const string PerpetvaScene = "D03Z01S06";

    internal static string CurrentScene => Core.LevelManager.currentLevel?.LevelName;

    /// <summary>A boss room whose boss is alive. A beaten boss's room is an ordinary room.</summary>
    internal static bool IsLive(string scene)
    {
        if (string.IsNullOrEmpty(scene)) return false;
        if (BossPortals.IsAmanecidaArena(scene)) return BossPortals.IsAmanecidaAlive();
        int arena = BossPortals.ConfessorArena(scene);
        if (arena != 0) return !BossPortals.IsConfessorArenaCompleted(arena);
        if (scene == LaudesScene && !Core.Events.GetFlag("SANTOS_LAUDES_ACTIVATED")) return false;
        return Rooms.TryGetValue(scene, out string flag) && !Core.Events.GetFlag(flag);
    }

    // Bosses whose sync is missing or untested: their entrance stays shut in co-op, with a message.
    // The setting openClosedBosses opens them for testing. Take a scene out once its fight is tested.
    private static readonly HashSet<string> Closed = new()
    {
        "D01Z04S18", "D02Z03S20", "D03BZ01S01", "D04Z02S22", "D05Z02S14", "D06Z01S25", "D07Z01S02",
        "D08Z01S01", "D09Z01S03", "D20Z02S08", "D01BZ08S01", LaudesScene, PerpetvaScene,
        "D21Z01S01", "D21Z01S02", "D21Z01S03", "D21Z01S04",
    };

    /// <summary>Asked about a live boss room only.</summary>
    internal static bool IsClosed(string scene) => Closed.Contains(scene) && !Main.Multiplayer.config.openClosedBosses;

    internal static bool IsKnown(string scene) => scene != null &&
        (Rooms.ContainsKey(scene) || BossPortals.IsAmanecidaArena(scene) || BossPortals.ConfessorArena(scene) != 0);

    internal static bool IsFightRunning()
    {
        foreach (BossFightManager fight in Object.FindObjectsOfType<BossFightManager>())
            if (fight.IsFightStarted) return true;
        if (CurrentScene != PerpetvaScene) return false;
        // No BossFightManager here. She is inactive until her fight starts, so finding her is enough.
        foreach (Perpetua perpetva in Object.FindObjectsOfType<Perpetua>())
            if (!perpetva.Status.Dead) return true;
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
