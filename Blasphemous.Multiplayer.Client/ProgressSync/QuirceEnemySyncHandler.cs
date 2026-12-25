using System.Collections.Generic;
using Gameplay.GameControllers.Bosses.BossFight;
using Gameplay.GameControllers.Bosses.Quirce;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Quirce, Returned by the Flames (<see cref="Quirce"/>), on the shared attack
/// replay (<see cref="BossReplayHandler"/>).
///
/// Some attacks begin with a jump to another place and then launch themselves a second time. That
/// second launch belongs to the attack already running: it is neither announced nor refused.
/// </summary>
public sealed class QuirceEnemySyncHandler : BossReplayHandler
{
    // Private vanilla fields, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<QuirceBehaviour, List<QuirceBehaviour.QUIRCE_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<QuirceBehaviour, List<QuirceBehaviour.QUIRCE_ATTACKS>>("queuedActions");
    }

    private Quirce _boss;
    private QuirceBehaviour _behaviour;
    private BossFightManager _fight;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Quirce;
        if (_boss != null) _behaviour = _boss.GetComponent<QuirceBehaviour>();
        _fight = FindObjectOfType<BossFightManager>();
    }

    protected override bool IsBusy => _behaviour.currentState == QuirceBehaviour.BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == QuirceBehaviour.BOSS_STATES.AVAILABLE_FOR_ACTION;
    // He is free as soon as the room loads.
    protected override bool IntroPlayed => _fight == null || _fight.IsFightStarted;

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        base.PrepareReplay(kind, data);
        // Only an interrupted attack leaves something here, and the next second launch would take it.
        Fields.Queue(_behaviour)?.Clear();
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((QuirceBehaviour.QUIRCE_ATTACKS)kind);

    protected override void Flash() => _boss.ColorFlash.TriggerColorFlash();

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath()
    {
        _behaviour.Death();
        _boss.Audio.PlayDeath();
    }
}

[HarmonyPatch(typeof(QuirceBehaviour), nameof(QuirceBehaviour.LaunchAction))]
internal static class QuirceLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(QuirceBehaviour __instance, QuirceBehaviour.QUIRCE_ATTACKS atk, bool checkReposition)
    {
        if (!checkReposition) return true;
        QuirceEnemySyncHandler handler = __instance.GetComponent<QuirceEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}
