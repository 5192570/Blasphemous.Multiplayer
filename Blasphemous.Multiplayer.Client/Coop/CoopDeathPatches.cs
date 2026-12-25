using System;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.BossFight;
using Gameplay.GameControllers.Entities;
using Gameplay.GameControllers.Penitent.Animator;
using Gameplay.GameControllers.Penitent.Damage;
using Gameplay.GameControllers.Penitent.Effects;
using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;
using PenitentEntity = Gameplay.GameControllers.Penitent.Penitent;

namespace Blasphemous.Multiplayer.Client.Coop;

internal static class CoopDeathAccess
{
    internal static CoopDeathManager Manager => Main.Multiplayer?.CoopDeathManager;
    internal static bool LocalDowned => Manager != null && Manager.Downed;
}

[HarmonyPatch(typeof(Entity), nameof(Entity.KillInstanteneously))]
internal static class CoopDeathKillPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Entity __instance)
    {
        if (CoopDeathAccess.Manager == null || __instance is not PenitentEntity penitent || penitent != Core.Logic.Penitent) return true;
        try { return CoopDeathAccess.Manager.OnKill(penitent); }
        catch (Exception e)
        {
            ModLog.Error($"[CoopDeath] death handling failed, vanilla death: {e}");
            return true;
        }
    }
}

[HarmonyPatch(typeof(PenitentEntity), nameof(PenitentEntity.Respawn))]
internal static class CoopDeathRespawnPatch
{
    [HarmonyPrefix]
    private static bool Prefix(PenitentEntity __instance) =>
        CoopDeathAccess.Manager == null || CoopDeathAccess.Manager.OnRespawn(__instance);
}

// Traps that leave no body to revive.
[HarmonyPatch]
internal static class CoopDeathBodylessPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CheckTrap), "SpikeTrapDamage");
        yield return AccessTools.Method(typeof(CheckTrap), "AbyssTrapDamage");
        yield return AccessTools.Method(typeof(FreeFallSensor), "KillPlayer");
    }

    [HarmonyPrefix]
    private static void Prefix()
    {
        if (CoopDeathAccess.Manager != null) CoopDeathAccess.Manager.BodylessKill = true;
    }

    [HarmonyFinalizer]
    private static void Finalizer(object __instance)
    {
        if (CoopDeathAccess.Manager == null) return;
        CoopDeathAccess.Manager.BodylessKill = false;
        CoopDeathAccess.Manager.RecoverBody(__instance);
    }
}

// "Reset to the last Prie Dieu" in the pause, options and map menus: online it counts as giving up.
[HarmonyPatch]
internal static class CoopDeathMenuResetPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(InGameMenuWidget), "Reset");
        yield return AccessTools.Method(typeof(OptionsWidget), "Option_Reset");
        yield return AccessTools.Method(typeof(MapMenuWidget), "Option_Reset");
    }

    [HarmonyPrefix]
    private static void Prefix()
    {
        if (CoopDeathAccess.Manager != null) CoopDeathAccess.Manager.IntentionalKill = true;
    }

    [HarmonyFinalizer]
    private static void Finalizer()
    {
        if (CoopDeathAccess.Manager != null) CoopDeathAccess.Manager.IntentionalKill = false;
    }
}

// "kill player prieudieu" must respawn at the shrine, not leave a downed body.
[HarmonyPatch(typeof(Gameplay.UI.Console.Kill), "KillPlayer")]
internal static class CoopDeathForcedKillPatch
{
    [HarmonyPrefix]
    private static void Prefix(bool forceInPrieudieu)
    {
        if (CoopDeathAccess.Manager != null) CoopDeathAccess.Manager.ForcedRespawn = forceInPrieudieu;
    }

    [HarmonyFinalizer]
    private static void Finalizer()
    {
        if (CoopDeathAccess.Manager != null) CoopDeathAccess.Manager.ForcedRespawn = false;
    }
}

// The game's "kill all" hits the player with no attacker, which throws and stops the loop there.
[HarmonyPatch(typeof(Gameplay.UI.Console.Kill), "KillAll")]
internal static class CoopDeathKillAllPatch
{
    [HarmonyPrefix]
    private static void Prefix(ref Entity[] entities, out PenitentEntity __state)
    {
        PenitentEntity player = Core.Logic.Penitent;
        __state = Array.IndexOf(entities, player) >= 0 ? player : null;
        if (__state != null) entities = Array.FindAll(entities, entity => entity != player);
    }

    [HarmonyPostfix]
    private static void Postfix(PenitentEntity __state)
    {
        if (__state != null) __state.KillInstanteneously();
    }
}

// A downed body takes no hits (a trap under it would otherwise hit it forever).
[HarmonyPatch]
internal static class CoopDeathNoDamagePatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(PenitentEntity), "Damage", new[] { typeof(Hit) });
        yield return AccessTools.Method(typeof(PenitentDamageArea), "TakeDamage");
    }

    [HarmonyPrefix]
    private static bool Prefix() => !CoopDeathAccess.LocalDowned;
}

// The animator input rewrites IS_DEAD from Status.Dead every frame; a downed body keeps it set.
[HarmonyPatch(typeof(AnimatorInyector), "Update")]
internal static class CoopDeathAnimatorPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        if (!CoopDeathAccess.LocalDowned || Core.Logic.Penitent == null) return;
        UnityEngine.Animator animator = Core.Logic.Penitent.Animator;
        if (animator != null && animator.enabled) animator.SetBool("IS_DEAD", true);
    }
}

[HarmonyPatch(typeof(GuiltManager), "OnPenitentDead")]
internal static class CoopDeathGuiltPatch
{
    [HarmonyPrefix]
    private static void Prefix() => CoopDeathAccess.Manager?.OnGuiltDrop();
}

// Vanilla returns the dropped Tears only under the penitence that drops them.
[HarmonyPatch(typeof(GuiltDropRecover), "GiveGuiltBonus")]
internal static class CoopDeathTearsPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        if (Core.GuiltManager.DropTearsAlongWithGuilt || Core.GuiltManager.DroppedTears <= 0f) return;
        Core.Logic.Penitent.Stats.Purge.Current += Core.GuiltManager.DroppedTears;
        Core.GuiltManager.DroppedTears = 0f;
    }
}

[HarmonyPatch(typeof(BossFightManager), nameof(BossFightManager.StartBossFight), new[] { typeof(bool) })]
internal static class CoopDeathBossStartPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        string scene = BossRooms.CurrentScene;
        Network.SharedDiagnosticLogger.Info($"[BossRoom] fight started in {scene}, known={BossRooms.IsKnown(scene)}");
        CoopDeathAccess.Manager?.OnBossFightStarted();
    }
}

[HarmonyPatch(typeof(BossFightManager), "OnDeathBoss")]
internal static class CoopDeathBossPatch
{
    [HarmonyPostfix]
    private static void Postfix() => CoopDeathAccess.Manager?.OnBossDefeated();
}

// The two ways a scene script takes control for a cutscene.
[HarmonyPatch(typeof(Tools.PlayMaker.Action.InputBlock), nameof(Tools.PlayMaker.Action.InputBlock.OnEnter))]
internal static class CoopCutsceneInputPatch
{
    [HarmonyPostfix]
    private static void Postfix(Tools.PlayMaker.Action.InputBlock __instance)
    {
        if (__instance.active.Value) CoopDeathAccess.Manager?.OnSceneCutscene(__instance.inputBlockName.Value);
    }
}

[HarmonyPatch(typeof(Gameplay.UI.Widgets.CinematicBars), nameof(Gameplay.UI.Widgets.CinematicBars.CinematicMode))]
internal static class CoopCutsceneBarsPatch
{
    [HarmonyPostfix]
    private static void Postfix(bool active)
    {
        if (active) CoopDeathAccess.Manager?.OnSceneCutscene("CINEMATIC_MODE");
    }
}
