using System.Collections;
using System.Collections.Generic;
using Blasphemous.ModdingAPI;
using Blasphemous.Multiplayer.Client.ProgressSync;
using Blasphemous.Multiplayer.Common.Enums;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua;
using HarmonyLib;
using Tools.Level;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>
/// Arenas entered by touching something instead of through a door: the Amanecidas' tombs and the
/// Confessor portals. The object's own script kneels, sets the fight's flags and teleports, for the
/// one player who touched it. In co-op the host's prompt replaces it, and every player gets the same
/// flags and the same teleport.
/// </summary>
internal static class BossPortals
{
    /// <summary>In a boss entry's door field: what follows is "teleport id" or "teleport id:weapon".</summary>
    private const string EntryPrefix = "PORTAL:";

    private const string TombName = "ACT_AMANECIDAS_TOMB";
    private const string ConfessorName = "ACT_ConfessorPortal";
    private const string ConfessorItem = "RB41"; // the portal does nothing for a player without it
    private const float RangeX = 2.5f;
    private const float RangeY = 2f;

    private sealed class Weapon
    {
        internal readonly string ActivatedFlag;
        internal readonly string DefeatedFlag;
        internal Weapon(string name, string defeatedName)
        {
            ActivatedFlag = $"SANTOS_AMANECIDA_{name}_ACTIVATED";
            DefeatedFlag = $"SANTOS_AMANECIDA_{defeatedName}_DEFEATED";
        }
    }

    // The game itself spells the falcata's defeat flag FACCATA.
    private static readonly Dictionary<string, Weapon> Weapons = new()
    {
        { "AXE", new Weapon("AXE", "AXE") },
        { "BOW", new Weapon("BOW", "BOW") },
        { "FALCATA", new Weapon("FALCATA", "FACCATA") },
        { "LANCE", new Weapon("LANCE", "LANCE") },
    };

    // Scene of a tomb -> its Amanecida, and the flag that makes the tomb appear.
    private static readonly Dictionary<string, KeyValuePair<string, string>> Tombs = new()
    {
        { "D03Z01S03", new("AXE", "SANTOS_AMANECIDA_LOCATION1_ACTIVATED") },
        { "D02Z02S14", new("BOW", "SANTOS_AMANECIDA_LOCATION2_ACTIVATED") },
        { "D04Z01S04", new("FALCATA", "SANTOS_AMANECIDA_LOCATION3_ACTIVATED") },
        { "D09Z01S01", new("LANCE", "SANTOS_AMANECIDA_LOCATION4_ACTIVATED") },
    };

    // Confessor rooms by the number of their arena (D19Z01S01 to S07), from 1.
    private static readonly string[] ConfessorRooms =
        { "D01Z04S17", "D02Z02S06", "D03Z03S14", "D17Z01S12", "D04Z02S17", "D05Z01S17", "D09Z01S13" };

    // Which of these an arena hands out depends on the ones already owned, on each player's own copy.
    private static readonly HashSet<string> AmanecidaRewards = new() { "QI107", "QI108", "QI109", "QI110" };
    private static readonly HashSet<string> ConfessorRewards =
        new() { "QI31", "QI32", "QI33", "QI34", "QI35", "QI79", "QI80", "QI81" };

    internal static bool IsAmanecidaArena(string scene) => scene != null && scene.StartsWith("D21Z01S0");

    /// <summary>1 to 7 in a Confessor arena, otherwise 0.</summary>
    internal static int ConfessorArena(string scene) =>
        scene != null && scene.Length == 9 && scene.StartsWith("D19Z01S0") && scene[8] >= '1' && scene[8] <= '7'
            ? scene[8] - '0' : 0;

    internal static bool IsConfessorArenaCompleted(int arena) => Core.Events.GetFlag($"CONFESSOR_{arena}_ARENACOMPLETED");

    /// <summary>The Amanecida that this player's flags chose for the arena is not dead yet.</summary>
    internal static bool IsAmanecidaAlive()
    {
        foreach (Weapon weapon in Weapons.Values)
            if (Core.Events.GetFlag(weapon.ActivatedFlag)) return !Core.Events.GetFlag(weapon.DefeatedFlag);
        return false;
    }

    /// <summary>The arena that the portal of this room leads to right now, or false.</summary>
    private static bool TryGetEntry(string room, out string scene, out string entry)
    {
        scene = entry = null;
        if (room == null) return false;

        if (Tombs.TryGetValue(room, out KeyValuePair<string, string> tomb))
        {
            if (!Core.Events.GetFlag(tomb.Value) || Core.Events.GetFlag(Weapons[tomb.Key].DefeatedFlag)) return false;
            // The tomb's script picks the arena by how many Amanecidas are dead, whichever they were.
            int dead = 0;
            foreach (Weapon weapon in Weapons.Values)
                if (Core.Events.GetFlag(weapon.DefeatedFlag)) dead++;
            scene = $"D21Z01S0{dead + 1}";
            entry = $"{EntryPrefix}TELEPORT_{scene}:{tomb.Key}";
            return true;
        }

        int arena = System.Array.IndexOf(ConfessorRooms, room) + 1;
        if (arena == 0 || IsConfessorArenaCompleted(arena)) return false;
        scene = $"D19Z01S0{arena}";
        entry = $"{EntryPrefix}TELEPORT_{scene}";
        return true;
    }

    private static bool IsPortal(Interactable interactable)
    {
        for (Transform at = interactable.transform; at != null; at = at.parent)
            if (at.name.StartsWith(TombName) || at.name.StartsWith(ConfessorName)) return true;
        return false;
    }

    /// <summary>The usable portal of the current room, or null.</summary>
    internal static Interactable Find()
    {
        if (!TryGetEntry(BossRooms.CurrentScene, out _, out _)) return null;
        foreach (Interactable interactable in Object.FindObjectsOfType<CustomInteraction>())
            if (interactable.isActiveAndEnabled && IsPortal(interactable)) return interactable;
        return null;
    }

    /// <summary>The player stands at the portal and could use it.</summary>
    internal static bool IsAt(Interactable portal, Vector3 player, out string scene, out string entry)
    {
        scene = entry = null;
        if (portal == null || !portal.isActiveAndEnabled) return false;
        Vector2 delta = portal.transform.position - player;
        return Mathf.Abs(delta.x) <= RangeX && Mathf.Abs(delta.y) <= RangeY &&
            TryGetEntry(BossRooms.CurrentScene, out scene, out entry) && HasPortalItem(scene);
    }

    private static bool HasPortalItem(string scene) =>
        ConfessorArena(scene) == 0 || Core.InventoryManager.IsRosaryBeadEquipped(ConfessorItem);

    /// <summary>The prompt, not the object, takes this player to the arena.</summary>
    internal static bool ReplacesUse(Interactable interactable) =>
        CoopDeathAccess.Manager != null && CoopDeathAccess.Manager.EntryRulesApply && IsPortal(interactable) &&
        TryGetEntry(BossRooms.CurrentScene, out string scene, out _) && HasPortalItem(scene);

    internal static bool IsEntry(string door) => door != null && door.StartsWith(EntryPrefix);

    /// <summary>What the portal's script does after its animation: the fight's flags, then the teleport.</summary>
    internal static void Enter(string entry)
    {
        string[] parts = entry.Substring(EntryPrefix.Length).Split(':');
        if (parts.Length > 1 && Weapons.ContainsKey(parts[1]))
        {
            foreach (KeyValuePair<string, Weapon> weapon in Weapons)
                Core.Events.SetFlag(weapon.Value.ActivatedFlag, weapon.Key == parts[1]);
        }
        Core.SpawnManager.Teleport(parts[0]);
    }

    /// <summary>The way out of a finished Confessor arena, as its own script takes it.</summary>
    internal static void LeaveConfessorArena(int arena) => Core.SpawnManager.Teleport($"TELEPORT_{ConfessorRooms[arena - 1]}");

    /// <summary>
    /// An arena's reward from another player waits until this player has left the arena. Received in
    /// the arena it would make this player's own script hand out the next reward in the row too.
    /// </summary>
    internal static bool HoldsReward(ProgressUpdate progress)
    {
        if (progress.Type != ProgressType.QuestItem) return false;
        string scene = BossRooms.CurrentScene;
        return (AmanecidaRewards.Contains(progress.Id) && IsAmanecidaArena(scene)) ||
            (ConfessorRewards.Contains(progress.Id) && ConfessorArena(scene) != 0);
    }
}

// Interactable.Use is small enough to be inlined into its caller; the virtual coroutine is not.
[HarmonyPatch(typeof(Interactable), "UseCorroutine")]
internal static class BossPortalUsePatch
{
    private static bool _failed;

    [HarmonyPrefix]
    private static bool Prefix(Interactable __instance, ref IEnumerator __result)
    {
        if (_failed) return true;
        try
        {
            if (!(__instance is CustomInteraction) || !BossPortals.ReplacesUse(__instance)) return true;
            __result = Nothing();
            return false;
        }
        catch (System.Exception exception)
        {
            _failed = true;
            ModLog.Error($"[BossRoom] portal check failed, portals work as in the original game: {exception}");
            return true;
        }
    }

    private static IEnumerator Nothing()
    {
        yield break;
    }
}

/// <summary>Perpetva's fight has no BossFightManager to announce its start.</summary>
[HarmonyPatch(typeof(PerpetuaFightSpawner), nameof(PerpetuaFightSpawner.SpawnFight))]
internal static class PerpetuaFightStartPatch
{
    [HarmonyPostfix]
    private static void Postfix() => CoopDeathAccess.Manager?.OnBossFightStarted();
}
