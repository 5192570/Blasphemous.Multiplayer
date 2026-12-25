using System.Collections.Generic;
using Gameplay.GameControllers.Bosses.BlindBaby;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Exposito, Scion of Abjuration (<see cref="WickerWurm"/>), on the shared attack
/// replay (<see cref="BossReplayHandler"/>).
///
/// The serpent moves along splines and swings around them, so its head never follows snapshots. What
/// an attack does depends on the side of the room it is on; the side is sent with every attack. The
/// child grabs each player on their own screen: the hand looks for the local Penitent only, and
/// nobody else is held.
/// </summary>
public sealed class WickerWurmEnemySyncHandler : BossReplayHandler
{
    // Private vanilla fields, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<WickerWurmBehaviour, int> MultiAttacks =
            AccessTools.FieldRefAccess<WickerWurmBehaviour, int>("multiAttackCounter");
        internal static readonly AccessTools.FieldRef<WickerWurmBehaviour, List<WickerWurmBehaviour.WICKERWURM_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<WickerWurmBehaviour, List<WickerWurmBehaviour.WICKERWURM_ATTACKS>>("queuedActions");
    }

    private WickerWurm _boss;
    private WickerWurmBehaviour _behaviour;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as WickerWurm;
        if (_boss != null) _behaviour = _boss.GetComponent<WickerWurmBehaviour>();
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;
    internal override bool HoldsFollowerPosition => true;

    // x = side of the room, y = multi attacks since the last grab (only a new host reads it).
    protected override Vector2 AttackData => new((int)_behaviour.currentSide, Fields.MultiAttacks(_behaviour));

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        _behaviour.currentSide = (WickerWurmBehaviour.WICKERWURM_SIDES)Mathf.RoundToInt(data.x);
        Fields.MultiAttacks(_behaviour) = Mathf.RoundToInt(data.y);
        Unqueue(Fields.Queue(_behaviour), (WickerWurmBehaviour.WICKERWURM_ATTACKS)kind);
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((WickerWurmBehaviour.WICKERWURM_ATTACKS)kind);

    protected override void Flash() => _boss.DamageFlash();

    // Also throws the head back when the hit lands in the middle of a lunge.
    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() => _behaviour.Death();
}

[HarmonyPatch(typeof(WickerWurmBehaviour), nameof(WickerWurmBehaviour.LaunchAction))]
internal static class WickerWurmLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(WickerWurmBehaviour __instance, WickerWurmBehaviour.WICKERWURM_ATTACKS atk)
    {
        WickerWurmEnemySyncHandler handler = __instance.GetComponent<WickerWurmEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}
