using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Stunt;
using Gameplay.GameControllers.Enemies.ViciousDasher.AI;
using Gameplay.GameControllers.Enemies.ViciousDasher.Animator;
using Gameplay.GameControllers.Entities;
using Gameplay.GameControllers.Penitent.Attack;
using HarmonyLib;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using ViciousDasherEnemy = Gameplay.GameControllers.Enemies.ViciousDasher.ViciousDasher;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// TEMPORARY probe for the vicious dasher parry bug: on the guest's game a successful-looking parry
/// sometimes leaves the dasher attacking with no stagger. Logs only the events of the parry chain
/// (parry check, Parry(), stagger state entry, what clears IS_PARRIED, recovery), never per frame.
/// Tag: [DasherParryDiag]. Remove once the cause is fixed.
/// </summary>
internal static class DasherParryProbe
{
    private static readonly int ParriedHash = Animator.StringToHash("IS_PARRIED");

    internal static string Describe(ViciousDasherEnemy dasher)
    {
        if (dasher == null) return "dasher=<null>";
        EnemySync sync = dasher.GetComponent<EnemySync>();
        string role = sync == null ? "unsynced" : sync.IsAuthority ? "authority" : "follower";
        Animator animator = dasher.Animator;
        string state = "<none>";
        bool parried = false, attack = false;
        if (animator != null)
        {
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            state = info.IsName("Parry") ? "Parry" : info.IsName("Attack1") ? "Attack1" : info.IsName("Attack2") ? "Attack2" :
                info.IsName("Idle") ? "Idle" : info.IsName("Dash") ? "Dash" : info.IsName("Death") ? "Death" : info.shortNameHash.ToString();
            parried = animator.GetBool(ParriedHash);
            attack = animator.GetBool("ATTACK");
        }
        string penitent = Core.Logic.Penitent == null ? "<none>" :
            $"penitentX={Core.Logic.Penitent.transform.position.x:0.00}, penitentFacing={Core.Logic.Penitent.Status.Orientation}";
        return $"role={role}, dasherX={dasher.transform.position.x:0.00}, dasherFacing={dasher.Status.Orientation}, {penitent}, " +
            $"anim={state}, IS_PARRIED={parried}, ATTACK={attack}, isAttacking={dasher.IsAttacking}, " +
            $"gotParry={(dasher.ViciousDasherBehaviour != null && dasher.ViciousDasherBehaviour.GotParry)}, " +
            $"lerping={(dasher.MotionLerper != null && dasher.MotionLerper.IsLerping)}, life={dasher.CurrentLife:0.#}, t={Time.realtimeSinceStartup:0.000}";
    }

    internal static string Callers()
    {
        StackFrame[] frames = new StackTrace(2, false).GetFrames();
        if (frames == null) return "<none>";
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < frames.Length && i < 5; i++)
        {
            System.Reflection.MethodBase method = frames[i].GetMethod();
            if (method == null) continue;
            if (text.Length > 0) text.Append(" < ");
            text.Append(method.DeclaringType == null ? "?" : method.DeclaringType.Name).Append('.').Append(method.Name);
        }
        return text.ToString();
    }

    internal static void Log(string message) => SharedDiagnosticLogger.Info("[DasherParryDiag] " + message);
}

/// <summary>The local player's parry check against a dasher hit: result and the facing test inputs.</summary>
[HarmonyPatch(typeof(PenitentSword), nameof(PenitentSword.SuccessParryChance))]
internal static class DasherParryProbeCheckPatch
{
    [HarmonyPostfix]
    private static void Postfix(Hit hit, bool __result)
    {
        if (hit.AttackingEntity == null || !EnemySyncManager.IsConnected) return;
        ViciousDasherEnemy dasher = hit.AttackingEntity.GetComponent<ViciousDasherEnemy>();
        if (dasher == null) return;
        DasherParryProbe.Log($"Parry check result={__result}, isParryable={dasher.IsParryable}, unparriable={hit.Unparriable}, {DasherParryProbe.Describe(dasher)}");
    }
}

[HarmonyPatch(typeof(ViciousDasherBehaviour), nameof(ViciousDasherBehaviour.Parry))]
internal static class DasherParryProbeParryPatch
{
    [HarmonyPostfix]
    private static void Postfix(ViciousDasherBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected) return;
        DasherParryProbe.Log($"Parry() ran: {DasherParryProbe.Describe(__instance.GetComponentInParent<ViciousDasherEnemy>())}");
    }
}

/// <summary>The stagger state (vanilla ParryBehaviour) actually entered.</summary>
[HarmonyPatch(typeof(ParryBehaviour), nameof(ParryBehaviour.OnStateEnter), new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class DasherParryProbeStateEnterPatch
{
    [HarmonyPostfix]
    private static void Postfix(Animator animator)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return;
        ViciousDasherEnemy dasher = animator.GetComponentInParent<ViciousDasherEnemy>();
        if (dasher == null) return;
        DasherParryProbe.Log($"Stagger state entered: {DasherParryProbe.Describe(dasher)}");
    }
}

/// <summary>Who clears IS_PARRIED, while it is set.</summary>
[HarmonyPatch(typeof(ViciousDasherAnimatorInyector), nameof(ViciousDasherAnimatorInyector.IsParried))]
internal static class DasherParryProbeClearPatch
{
    [HarmonyPrefix]
    private static void Prefix(ViciousDasherAnimatorInyector __instance, bool isParried)
    {
        if (isParried || __instance == null || !EnemySyncManager.IsConnected) return;
        ViciousDasherEnemy dasher = __instance.GetComponentInParent<ViciousDasherEnemy>();
        if (dasher == null || dasher.Animator == null || !dasher.Animator.GetBool("IS_PARRIED")) return;
        DasherParryProbe.Log($"IS_PARRIED cleared by {DasherParryProbe.Callers()}: {DasherParryProbe.Describe(dasher)}");
    }
}

/// <summary>The vanilla recovery (ParryBehaviour after ~1 s, or a hit's reset).</summary>
[HarmonyPatch(typeof(ViciousDasherBehaviour), nameof(ViciousDasherBehaviour.Alive))]
internal static class DasherParryProbeAlivePatch
{
    [HarmonyPrefix]
    private static void Prefix(ViciousDasherBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected) return;
        // A host mirroring a guest's parry skips Alive every frame of the stagger: not a recovery.
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindHandler(__instance);
        if (handler != null && handler.SuppressNativeParryRecovery) return;
        DasherParryProbe.Log($"Alive() (recovery) by {DasherParryProbe.Callers()}: {DasherParryProbe.Describe(__instance.GetComponentInParent<ViciousDasherEnemy>())}");
    }
}
