using Framework.Managers;
using Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Perpetva (<see cref="Perpetua"/>), on the shared attack replay
/// (<see cref="BossReplayHandler"/>): in her own fight and as Esdras's helper. She may fight beside
/// him, so her target and random numbers have their own channel.
/// </summary>
public sealed class PerpetuaEnemySyncHandler : BossReplayHandler
{
    private Perpetua _boss;
    private PerpetuaBehaviour _behaviour;

    protected override int Channel => 1;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Perpetua;
        if (_boss != null) _behaviour = _boss.GetComponent<PerpetuaBehaviour>();
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;

    protected override void Launch(int kind) => _behaviour.LaunchAction((PerpetuaBehaviour.Perpetua_ATTACKS)kind);

    protected override void Flash() => _boss.DamageFlash();

    protected override void PlayDeath() => _behaviour.Death();
}

[HarmonyPatch(typeof(PerpetuaBehaviour), nameof(PerpetuaBehaviour.LaunchAction))]
internal static class PerpetuaLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(PerpetuaBehaviour __instance, PerpetuaBehaviour.Perpetua_ATTACKS atk)
    {
        PerpetuaEnemySyncHandler handler = __instance.GetComponent<PerpetuaEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}

/// <summary>
/// Vanilla notices the local Penitent in the path of her dash and then hurts her target, which may be
/// another player. The player it noticed is the one to hurt.
/// </summary>
[HarmonyPatch(typeof(PerpetuaBehaviour), "AttackOnStartDash")]
internal static class PerpetuaDashStartPatch
{
    [HarmonyPrefix]
    private static void Prefix(PerpetuaBehaviour __instance, out GameObject __state)
    {
        __state = null;
        if (!EnemySyncManager.IsConnected || __instance.Perpetua == null || Core.Logic.Penitent == null) return;
        __state = __instance.Perpetua.Target;
        __instance.Perpetua.Target = Core.Logic.Penitent.gameObject;
    }

    [HarmonyPostfix]
    private static void Postfix(PerpetuaBehaviour __instance, GameObject __state)
    {
        if (__state != null) __instance.Perpetua.Target = __state;
    }
}
