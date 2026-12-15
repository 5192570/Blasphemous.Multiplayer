using Blasphemous.CheatConsole;
using Blasphemous.ModdingAPI;
using Gameplay.GameControllers.Enemies.Framework.Damage;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using PenitentEntity = Gameplay.GameControllers.Penitent.Penitent;

namespace Blasphemous.Multiplayer.Client;

/// <summary>
/// Testing cheats. State lives only in memory: nothing is written to stats or the save,
/// so closing the game with a cheat on leaves no trace. Both reset to off on game start.
/// </summary>
internal static class DebugCheats
{
    internal const float MinAttackMultiplier = 1f;
    internal const float MaxAttackMultiplier = 5f;

    internal static bool Immortal;
    internal static float AttackMultiplier = 1f;

    internal static string Describe() =>
        string.Format(CultureInfo.InvariantCulture, "immortal={0}, attack={1:0.#}x", Immortal ? "on" : "off", AttackMultiplier);
}

/// <summary><c>dbg</c> console command: immortal toggle and attack multiplier.</summary>
public sealed class DebugCheatCommand : ModCommand
{
    protected override string CommandName => "dbg";

    protected override bool AllowUppercase => false;

    protected override Dictionary<string, Action<string[]>> AddSubCommands()
    {
        return new Dictionary<string, Action<string[]>>
        {
            { "help", Help },
            { "status", Status },
            { "immortal", Immortal },
            { "attack", Attack },
        };
    }

    private void Help(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;
        Write("dbg immortal [on|off]: Toggle (or set) taking no damage from hits");
        Write("dbg attack <1-5>: Multiply your damage to enemies, in 0.5 steps (1 = normal)");
        Write("dbg status: Show current cheat state");
        Write("Cheats are memory-only and reset when the game restarts.");
    }

    private void Status(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;
        Write(DebugCheats.Describe());
    }

    private void Immortal(string[] parameters)
    {
        if (parameters.Length == 0) DebugCheats.Immortal = !DebugCheats.Immortal;
        else if (parameters.Length == 1 && parameters[0] == "on") DebugCheats.Immortal = true;
        else if (parameters.Length == 1 && parameters[0] == "off") DebugCheats.Immortal = false;
        else
        {
            Write("Usage: dbg immortal [on|off]");
            return;
        }
        Report();
    }

    private void Attack(string[] parameters)
    {
        if (parameters.Length == 0)
        {
            Write(DebugCheats.Describe());
            return;
        }

        string text = parameters[0].EndsWith("x") ? parameters[0].Substring(0, parameters[0].Length - 1) : parameters[0];
        if (parameters.Length != 1 ||
            !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
            value < DebugCheats.MinAttackMultiplier || value > DebugCheats.MaxAttackMultiplier ||
            Mathf.Abs(value * 2f - Mathf.Round(value * 2f)) > 0.001f)
        {
            Write("Usage: dbg attack <1-5> in 0.5 steps, for example: dbg attack 1.5");
            return;
        }

        DebugCheats.AttackMultiplier = value;
        Report();
    }

    private void Report()
    {
        string state = DebugCheats.Describe();
        Write(state);
        ModLog.Info("[DebugCheats] " + state);
    }
}

/// <summary>Immortal: the Penitent loses no health from damage. Max health is never touched.</summary>
[HarmonyPatch(typeof(Entity), nameof(Entity.Damage))]
internal static class DebugImmortal_Patch
{
    [HarmonyPriority(Priority.First)]
    [HarmonyPrefix]
    private static void Prefix(Entity __instance, ref float amount)
    {
        if (DebugCheats.Immortal && __instance is PenitentEntity) amount = 0f;
    }
}

/// <summary>
/// Attack multiplier: scales hits the local Penitent lands on enemies. Runs before the enemy
/// sync capture on the same method, so synced damage reports carry the multiplied amount.
/// </summary>
[HarmonyPatch(typeof(EnemyDamageArea), nameof(EnemyDamageArea.TakeDamage))]
internal static class DebugAttackMultiplier_Patch
{
    [HarmonyPriority(Priority.First)]
    [HarmonyPrefix]
    private static void Prefix(ref Hit hit)
    {
        if (DebugCheats.AttackMultiplier == 1f || hit.AttackingEntity == null) return;
        if (hit.AttackingEntity.GetComponentInParent<PenitentEntity>() == null) return;
        hit.DamageAmount *= DebugCheats.AttackMultiplier;
    }
}
