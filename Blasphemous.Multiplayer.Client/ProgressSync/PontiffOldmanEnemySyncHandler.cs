using System.Collections.Generic;
using Gameplay.GameControllers.Bosses.PontiffOldman;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for His Holiness Escribar (<see cref="PontiffOldman"/>), on the shared attack
/// replay (<see cref="BossReplayHandler"/>).
///
/// Every hit interrupts him and every third one makes him vanish. Vanilla starts that escape without
/// its launch method, so each copy runs it by itself from the same hits.
/// </summary>
public sealed class PontiffOldmanEnemySyncHandler : BossReplayHandler
{
    // Private vanilla fields, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<PontiffOldmanBehaviour, List<PontiffOldmanBehaviour.PontiffOldman_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<PontiffOldmanBehaviour, List<PontiffOldmanBehaviour.PontiffOldman_ATTACKS>>("queuedActions");
    }

    private PontiffOldman _boss;
    private PontiffOldmanBehaviour _behaviour;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as PontiffOldman;
        if (_boss != null) _behaviour = _boss.GetComponent<PontiffOldmanBehaviour>();
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;
    // The lightning storm alone lasts up to ten seconds.
    protected override float ForceAfter => 12f;

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        base.PrepareReplay(kind, data);
        Unqueue(Fields.Queue(_behaviour), (PontiffOldmanBehaviour.PontiffOldman_ATTACKS)kind);
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((PontiffOldmanBehaviour.PontiffOldman_ATTACKS)kind);

    protected override void Flash() => _boss.DamageFlash();

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() => _behaviour.Death();
}

[HarmonyPatch(typeof(PontiffOldmanBehaviour), nameof(PontiffOldmanBehaviour.LaunchAction))]
internal static class PontiffOldmanLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(PontiffOldmanBehaviour __instance, PontiffOldmanBehaviour.PontiffOldman_ATTACKS atk)
    {
        PontiffOldmanEnemySyncHandler handler = __instance.GetComponent<PontiffOldmanEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}
