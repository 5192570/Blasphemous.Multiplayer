using Blasphemous.CheatConsole;
using Blasphemous.ModdingAPI;
using Framework.Managers;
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
    /// <summary>How <c>dbg execution</c> opens executions on executable enemies.</summary>
    internal enum ExecutionMode
    {
        /// <summary>Vanilla rules.</summary>
        Off,
        /// <summary>A killing heavy hit always opens the execution (the kill counter is always ready).</summary>
        Heavy,
        /// <summary>Any hit opens the execution at once (the game's developer switch).</summary>
        Any,
    }

    internal const float MinAttackMultiplier = 1f;
    internal const float MaxAttackMultiplier = 5f;

    internal static bool Immortal;
    internal static float AttackMultiplier = 1f;
    internal static ExecutionMode Execution = ExecutionMode.Off;

    internal static string Describe() =>
        string.Format(CultureInfo.InvariantCulture, "immortal={0}, attack={1:0.#}x, execution={2}",
            Immortal ? "on" : "off", AttackMultiplier, Execution.ToString().ToLowerInvariant());
}

/// <summary><c>dbg</c> console command: immortal toggle, attack multiplier and execution mode.</summary>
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
            { "execution", Execution },
        };
    }

    private void Help(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;
        Write("dbg immortal [on|off]: Toggle (or set) taking no damage from hits");
        Write("dbg attack <1-5>: Multiply your damage to enemies, in 0.5 steps (1 = normal)");
        Write("dbg execution <heavy|any|off>: heavy = every killing heavy hit on an executable enemy opens its execution; any = every hit on one opens it at once");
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

    private void Execution(string[] parameters)
    {
        if (parameters.Length == 0)
        {
            Write(DebugCheats.Describe());
            return;
        }
        if (parameters.Length == 1 && parameters[0] == "heavy") DebugCheats.Execution = DebugCheats.ExecutionMode.Heavy;
        else if (parameters.Length == 1 && parameters[0] == "any") DebugCheats.Execution = DebugCheats.ExecutionMode.Any;
        else if (parameters.Length == 1 && parameters[0] == "off") DebugCheats.Execution = DebugCheats.ExecutionMode.Off;
        else
        {
            Write("Usage: dbg execution <heavy|any|off>");
            return;
        }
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

/// <summary>
/// <c>dbg execution</c>. Every way into an execution goes through <see cref="Enemy.Execution(Hit)"/>
/// (no enemy class overrides it), so one patch covers all enemies, debug-spawned or authored, with
/// no per-enemy tracking. Both modes only change the inputs that method reads, for the duration
/// of the call, and put them back afterwards:
/// <list type="bullet">
/// <item><b>heavy</b>: <c>ExecutionController.CurrentEnemyCanBeExecuted</c> (the kill counter that
/// decides whether a killing heavy hit executes) reads as ready. Vanilla clears it when an
/// execution fires; that reset is kept.</item>
/// <item><b>any</b>: <see cref="Enemy.DebugExecutionActive"/>, the flag behind the game's own
/// <c>execution</c> console command, reads as on, so any hit opens the execution.</item>
/// </list>
/// The enemy must still be executable, and not on a platform the game marks as non-execution.
/// While connected, enemies whose sync handler disables execution online still refuse it
/// (<c>EnemyNoExecutionOnlinePatch</c> skips the method).
/// </summary>
[HarmonyPatch(typeof(Enemy), nameof(Enemy.Execution))]
internal static class DebugExecution_Patch
{
    // The setter is private; it is called through reflection (Mono can refuse direct access).
    private static readonly System.Reflection.MethodInfo CanBeExecutedSetter =
        AccessTools.PropertySetter(typeof(ExecutionController), nameof(ExecutionController.CurrentEnemyCanBeExecuted));

    private struct Saved
    {
        public bool Active;
        public bool ForcedDebugFlag;
        public bool ForcedCounter;
    }

    [HarmonyPrefix]
    private static void Prefix(Enemy __instance, out Saved __state)
    {
        __state = default;
        if (DebugCheats.Execution == DebugCheats.ExecutionMode.Off || __instance == null || !__instance.IsExecutable) return;
        __state.Active = true;

        if (DebugCheats.Execution == DebugCheats.ExecutionMode.Any)
        {
            if (!__instance.DebugExecutionActive)
            {
                __instance.DebugExecutionActive = true;
                __state.ForcedDebugFlag = true;
            }
            return;
        }

        ExecutionController controller = Core.Logic == null ? null : Core.Logic.ExecutionController;
        if (controller == null || CanBeExecutedSetter == null || controller.CurrentEnemyCanBeExecuted) return;
        CanBeExecutedSetter.Invoke(controller, new object[] { true });
        __state.ForcedCounter = true;
    }

    [HarmonyPostfix]
    private static void Postfix(Enemy __instance, bool __result, Saved __state)
    {
        if (!__state.Active) return;
        if (__state.ForcedDebugFlag && __instance != null) __instance.DebugExecutionActive = false;
        if (__state.ForcedCounter)
        {
            ExecutionController controller = Core.Logic == null ? null : Core.Logic.ExecutionController;
            // It was not ready before the call. If an execution fired, vanilla already cleared it.
            if (controller != null && controller.CurrentEnemyCanBeExecuted)
                CanBeExecutedSetter.Invoke(controller, new object[] { false });
        }
        if (__result) ModLog.Info($"[DebugCheats] Execution opened by dbg execution {DebugCheats.Execution.ToString().ToLowerInvariant()} on {__instance?.name}");
    }
}
