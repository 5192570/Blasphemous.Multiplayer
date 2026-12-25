using System.Collections.Generic;
using System.Reflection;
using DG.Tweening;
using Gameplay.GameControllers.Bosses.EcclesiaBros.Esdras;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Esdras (<see cref="Esdras"/>), on the shared attack replay
/// (<see cref="BossReplayHandler"/>).
///
/// Between attacks he stands still and followers take his place from the host. A parry staggers him:
/// the player who parried runs vanilla's parry, and the other copies play the same stagger without it
/// (hard rule: never call the native Parry on another player's copy). The hits he takes while he
/// recovers run vanilla's reaction on every copy, so he answers with the same counter everywhere.
/// He calls Perpetva himself on every copy; she has her own handler.
/// </summary>
public sealed class EsdrasEnemySyncHandler : BossReplayHandler
{
    private const int ReactionParried = 1;

    // Private vanilla members, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<EsdrasBehaviour, List<EsdrasBehaviour.Esdras_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<EsdrasBehaviour, List<EsdrasBehaviour.Esdras_ATTACKS>>("queuedActions");
        internal static readonly MethodInfo Wait = AccessTools.Method(typeof(EsdrasBehaviour), "StartWaitingPeriod");
    }

    private Esdras _boss;
    private EsdrasBehaviour _behaviour;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Esdras;
        if (_boss != null) _behaviour = _boss.GetComponent<EsdrasBehaviour>();
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        base.PrepareReplay(kind, data);
        Unqueue(Fields.Queue(_behaviour), (EsdrasBehaviour.Esdras_ATTACKS)kind);
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((EsdrasBehaviour.Esdras_ATTACKS)kind);

    protected override void Flash() => _boss.DamageFlash();

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() => _behaviour.Death();

    internal void NoteLocalParry() => SendReaction(ReactionParried, _boss.transform.position);

    // The steps of EsdrasBehaviour.Parry that show the stagger.
    protected override void ApplyReaction(int reaction, Vector2 data, string playerName)
    {
        if (reaction != ReactionParried) return;
        _behaviour.StopAllCoroutines();
        _behaviour.SetGhostTrail(false);
        _behaviour.transform.DOKill();
        _boss.AnimatorInyector.Parry();
        _behaviour.BackDisplacement(0.5f, 1f);
        _behaviour.SetRecovering(true);
        Fields.Wait.Invoke(_behaviour, new object[] { 1f });
    }
}

[HarmonyPatch(typeof(EsdrasBehaviour), nameof(EsdrasBehaviour.LaunchAction))]
internal static class EsdrasLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(EsdrasBehaviour __instance, EsdrasBehaviour.Esdras_ATTACKS atk)
    {
        EsdrasEnemySyncHandler handler = __instance.GetComponent<EsdrasEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}

[HarmonyPatch(typeof(EsdrasBehaviour), nameof(EsdrasBehaviour.Parry))]
internal static class EsdrasParryPatch
{
    [HarmonyPostfix]
    private static void Postfix(EsdrasBehaviour __instance)
    {
        EsdrasEnemySyncHandler handler = __instance.GetComponent<EsdrasEnemySyncHandler>();
        if (handler != null) handler.NoteLocalParry();
    }
}
