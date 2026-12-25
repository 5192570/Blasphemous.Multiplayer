using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Blasphemous.Multiplayer.Client.Network;
using Gameplay.GameControllers.Penitent;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Points the code of the replayed bosses at <see cref="BossRandom"/> and <see cref="BossAim"/>.
/// Coroutines and lambdas count: vanilla draws most of its numbers inside them. A new boss adds the
/// classes its attacks run in to <see cref="BossTypes"/>.
/// </summary>
[HarmonyPatch]
internal static class BossCodePatch
{
    // Class -> channel (BossReplayHandler.Channel): 0 the boss of the room, 1 Perpetva.
    private static readonly Dictionary<Type, int> BossTypes = new()
    {
        // Tres Angustias
        { typeof(Gameplay.GameControllers.Bosses.TresAngustias.TresAngustiasMasterBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.TresAngustias.SingleAnguishBehaviour), 0 },
        { typeof(AnguishBossfightConfig), 0 },
        { typeof(FloatingWeapon), 0 },
        // Our Lady of the Charred Visage
        { typeof(Gameplay.GameControllers.Bosses.BurntFace.AI.BurntFaceBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.BurntFace.BurntFaceBossFightPoints), 0 },
        // Perpetva
        { typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua.PerpetuaBehaviour), 1 },
        // Esdras
        { typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Esdras.EsdrasBehaviour), 0 },
        // Melquiades
        { typeof(Gameplay.GameControllers.Bosses.BejeweledSaint.IA.BejeweledSaintBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.BejeweledSaint.Attack.BejeweledSmashHandManager), 0 },
        { typeof(Gameplay.GameControllers.Bosses.BejeweledSaint.Attack.BejeweledSaintArmAttack), 0 },
        { typeof(Gameplay.GameControllers.Bosses.BejeweledSaint.BsDivineBeamManager), 0 },
        // Exposito
        { typeof(Gameplay.GameControllers.Bosses.BlindBaby.WickerWurmBehaviour), 0 },
        { typeof(BlindBabyPoints), 0 },
        { typeof(BodyChainMaster), 0 },
        // Quirce
        { typeof(Gameplay.GameControllers.Bosses.Quirce.QuirceBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.Quirce.QuirceBossFightPoints), 0 },
        // Crisanta
        { typeof(Gameplay.GameControllers.Bosses.Crisanta.CrisantaBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.Crisanta.Animator.CrisantaAnimatorInyector), 0 },
        // Escribar
        { typeof(Gameplay.GameControllers.Bosses.PontiffOldman.PontiffOldmanBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.PontiffOldman.PontiffOldmanBossfightPoints), 0 },
        { typeof(Gameplay.GameControllers.Bosses.Generic.Attacks.BossMachinegunShooter), 0 },
        // Last Son of the Miracle
        { typeof(Gameplay.GameControllers.Bosses.PontiffGiant.PontiffGiantBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.PontiffSword.PontiffSwordBehaviour), 0 },
        // Amanecidas and Laudes
        { typeof(Gameplay.GameControllers.Bosses.Amanecidas.AmanecidasBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Bosses.Quirce.Attack.BossSpawnedGeoAttack), 0 },
        { typeof(Gameplay.GameControllers.Enemies.Framework.IA.WaitSeconds_EnemyAction), 0 },
        { typeof(Gameplay.GameControllers.Enemies.Framework.IA.MoveEasing_EnemyAction), 0 },
        // Isidora
        { typeof(Gameplay.GameControllers.Bosses.Isidora.IsidoraBehaviour), 0 },
        { typeof(Gameplay.GameControllers.Enemies.Projectiles.HomingProjectile), 0 },
        // Sierpes
        { typeof(Gameplay.GameControllers.Bosses.Snake.SnakeBehaviour), 0 },
        // Attack parts several bosses share
        { typeof(Gameplay.GameControllers.Bosses.Quirce.Attack.BossAreaSummonAttack), 0 },
    };

    internal static IEnumerable<Type> Classes => BossTypes.Keys;

    private static readonly MethodInfo GetTransform = AccessTools.PropertyGetter(typeof(Component), nameof(Component.transform));
    private static readonly MethodInfo GetPosition = AccessTools.Method(typeof(Penitent), nameof(Penitent.GetPosition));
    private static readonly MethodInfo AimTransform = AccessTools.Method(typeof(BossAim), nameof(BossAim.TransformOf));
    private static readonly MethodInfo AimPosition = AccessTools.Method(typeof(BossAim), nameof(BossAim.PositionOf));

    private static readonly Dictionary<MethodInfo, MethodInfo> RandomCalls = new()
    {
        { AccessTools.Method(typeof(UnityEngine.Random), "Range", new[] { typeof(float), typeof(float) }),
          AccessTools.Method(typeof(BossRandom), "Range", new[] { typeof(float), typeof(float), typeof(int) }) },
        { AccessTools.Method(typeof(UnityEngine.Random), "Range", new[] { typeof(int), typeof(int) }),
          AccessTools.Method(typeof(BossRandom), "Range", new[] { typeof(int), typeof(int), typeof(int) }) },
        { AccessTools.PropertyGetter(typeof(UnityEngine.Random), "value"), AccessTools.Method(typeof(BossRandom), nameof(BossRandom.Value)) },
        { AccessTools.PropertyGetter(typeof(UnityEngine.Random), "insideUnitSphere"), AccessTools.Method(typeof(BossRandom), nameof(BossRandom.InsideUnitSphere)) },
    };

    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        List<MethodBase> found = new();
        foreach (Type type in BossTypes.Keys) Collect(type, found);
        SharedDiagnosticLogger.Info($"[BossSync] Boss code to patch: {found.Count} methods in {BossTypes.Count} classes");
        return found;
    }

    private static void Collect(Type type, List<MethodBase> found)
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (MethodInfo method in type.GetMethods(All))
        {
            if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
            if (NeedsPatch(method)) found.Add(method);
        }
        foreach (Type nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            if (!nested.IsGenericTypeDefinition && !nested.IsEnum) Collect(nested, found);
    }

    private static bool NeedsPatch(MethodInfo method)
    {
        foreach (KeyValuePair<OpCode, object> instruction in PatchProcessor.ReadMethodBody(method))
        {
            if (instruction.Value is not MethodInfo called) continue;
            if (RandomCalls.ContainsKey(called) || called == GetPosition || (called.ReturnType == typeof(Penitent) && !called.IsStatic)) return true;
            // Reads of a stored Penitent: "ldfld p, get_transform".
            if (called == GetTransform && StoresPenitent(method.DeclaringType)) return true;
        }
        return false;
    }

    private static bool StoresPenitent(Type type)
    {
        foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            if (field.FieldType == typeof(Penitent)) return true;
        return false;
    }

    private static int ChannelOf(Type type)
    {
        for (; type != null; type = type.DeclaringType)
            if (BossTypes.TryGetValue(type, out int channel)) return channel;
        return 0;
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        List<CodeInstruction> code = new(instructions);
        List<CodeInstruction> result = new(code.Count + 8);
        int channel = ChannelOf(original.DeclaringType);
        string name = original.DeclaringType.FullName + "." + original.Name;
        IList<LocalVariableInfo> locals = original.GetMethodBody().LocalVariables;
        int draws = 0;
        for (int i = 0; i < code.Count; i++)
        {
            CodeInstruction instruction = code[i];
            if (instruction.operand is MethodInfo called)
            {
                if (RandomCalls.TryGetValue(called, out MethodInfo random))
                {
                    int site = (int)(BossRandom.Hash(name + "#" + draws++) & 0x7FFFFFFE) | channel;
                    Replace(result, instruction, random, site);
                    continue;
                }
                if (called == GetPosition)
                {
                    Replace(result, instruction, AimPosition, channel);
                    continue;
                }
                if (called == GetTransform && i > 0 && LoadsPenitent(code[i - 1], original, locals))
                {
                    Replace(result, instruction, AimTransform, channel);
                    continue;
                }
            }
            result.Add(instruction);
        }
        return result;
    }

    // The original call becomes "push number, call replacement"; jumps to it land on the push.
    private static void Replace(List<CodeInstruction> result, CodeInstruction original, MethodInfo replacement, int number)
    {
        CodeInstruction push = new(OpCodes.Ldc_I4, number);
        push.labels.AddRange(original.labels);
        push.blocks.AddRange(original.blocks);
        result.Add(push);
        result.Add(new CodeInstruction(OpCodes.Call, replacement));
    }

    private static bool LoadsPenitent(CodeInstruction instruction, MethodBase original, IList<LocalVariableInfo> locals)
    {
        switch (instruction.operand)
        {
            case MethodInfo method: return method.ReturnType == typeof(Penitent);
            case FieldInfo field: return field.FieldType == typeof(Penitent);
            case LocalBuilder local when IsLocalLoad(instruction.opcode): return local.LocalType == typeof(Penitent);
        }
        int index = instruction.opcode == OpCodes.Ldloc_0 ? 0 : instruction.opcode == OpCodes.Ldloc_1 ? 1 :
            instruction.opcode == OpCodes.Ldloc_2 ? 2 : instruction.opcode == OpCodes.Ldloc_3 ? 3 : -1;
        if (index >= 0) return index < locals.Count && locals[index].LocalType == typeof(Penitent);
        int argument = instruction.opcode == OpCodes.Ldarg_0 ? 0 : instruction.opcode == OpCodes.Ldarg_1 ? 1 :
            instruction.opcode == OpCodes.Ldarg_2 ? 2 : instruction.opcode == OpCodes.Ldarg_3 ? 3 : -1;
        if (!original.IsStatic) argument--;
        ParameterInfo[] parameters = original.GetParameters();
        return argument >= 0 && argument < parameters.Length && parameters[argument].ParameterType == typeof(Penitent);
    }

    private static bool IsLocalLoad(OpCode opcode) => opcode == OpCodes.Ldloc || opcode == OpCodes.Ldloc_S;
}

/// <summary>
/// Followers do not even pick an attack: picking takes from vanilla's queue, and combos look at
/// what is left there. Tres Angustias has her own version of this patch.
/// </summary>
[HarmonyPatch]
internal static class BossFollowerChoicePatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (Type type in BossCodePatch.Classes)
        {
            if (type == typeof(Gameplay.GameControllers.Bosses.TresAngustias.TresAngustiasMasterBehaviour)) continue;
            foreach (string name in new[] { "LaunchRandomAction", "LaunchAutomaticAction" })
            {
                MethodInfo method = type.GetMethod(name, AccessTools.allDeclared, null, Type.EmptyTypes, null);
                if (method != null) yield return method;
            }
        }
    }

    [HarmonyPrefix]
    private static bool Prefix(MonoBehaviour __instance)
    {
        BossReplayHandler handler = __instance.GetComponent<BossReplayHandler>();
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>
/// Vanilla's death method of a replayed boss runs once per copy, whether a local hit or the
/// authority's report starts it.
/// </summary>
[HarmonyPatch]
internal static class BossDeathOncePatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.TresAngustias.TresAngustiasMasterBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.BurntFace.AI.BurntFaceBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua.PerpetuaBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Esdras.EsdrasBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.BlindBaby.WickerWurmBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Quirce.QuirceBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Crisanta.CrisantaBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.PontiffOldman.PontiffOldmanBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.PontiffGiant.PontiffGiantBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Amanecidas.AmanecidasBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Isidora.IsidoraBehaviour), "Death");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Snake.SnakeBehaviour), "Death");
    }

    [HarmonyPrefix]
    private static bool Prefix(MonoBehaviour __instance)
    {
        BossReplayHandler handler = __instance == null ? null : __instance.GetComponent<BossReplayHandler>();
        return handler == null || handler.AllowDeath();
    }
}
