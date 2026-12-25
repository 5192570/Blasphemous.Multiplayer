using Framework.Managers;
using Gameplay.GameControllers.Bosses.TresAngustias;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Tres Angustias (<see cref="TresAngustiasMaster"/>), on the shared attack replay
/// (<see cref="BossReplayHandler"/>).
///
/// The master owns the life, the attacks and the merged body; the three sisters only dance along a
/// path and act for it, and their hits reach the master through vanilla. Two things run on their own
/// clock and are sent with each attack instead of a position: how far the dance has gone, and how high
/// the tower has scrolled. A follower whose tower is behind or ahead scrolls a little faster or slower
/// until it matches, so nobody's floor jumps.
/// </summary>
public sealed class TresAngustiasEnemySyncHandler : BossReplayHandler
{
    // Private vanilla fields, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<SingleAnguishBehaviour, float> Dance =
            AccessTools.FieldRefAccess<SingleAnguishBehaviour, float>("_updateCounter");
        internal static readonly AccessTools.FieldRef<ScrollableModulesManager, float> Height =
            AccessTools.FieldRefAccess<ScrollableModulesManager, float>("_totalHeight");
    }

    private TresAngustiasMaster _boss;
    private TresAngustiasMasterBehaviour _behaviour;
    private ScrollableModulesManager _scroll;
    private float _scrollSpeed;
    private float _hostHeight;
    private float _hostHeightAt = -1f;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as TresAngustiasMaster;
        if (_boss == null) return;
        _behaviour = _boss.GetComponent<TresAngustiasMasterBehaviour>();
        _scroll = _behaviour.scrollManager;
        _scrollSpeed = _scroll == null ? 0f : _scroll.speed;
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;
    // The master is already free before its intro.
    protected override bool IntroPlayed => !_boss.Invencible;
    // The master follows the same path as its sisters, or stands where an attack put it.
    internal override bool HoldsFollowerPosition => true;

    protected override Vector2 AttackData =>
        new(Fields.Dance(_behaviour.singleAnguishLance.Behaviour), _scroll == null ? 0f : Fields.Height(_scroll));

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        Fields.Dance(_behaviour.singleAnguishLance.Behaviour) = data.x;
        Fields.Dance(_behaviour.singleAnguishMace.Behaviour) = data.x;
        Fields.Dance(_behaviour.singleAnguishShield.Behaviour) = data.x;
        _hostHeight = data.y;
        _hostHeightAt = Time.time;
    }

    protected override void Launch(int kind) => _behaviour.LaunchActionFromBehaviourTree((MASTER_ANGUISH_ATTACKS)kind);

    internal override void OnSyncUpdate()
    {
        base.OnSyncUpdate();
        if (_scroll == null) return;
        _scroll.speed = _scrollSpeed;
        if (!IsFollowerCopy || IsDead || _hostHeightAt < 0f || !_scroll.scrollActive) return;
        float behind = _hostHeight + _scrollSpeed * (Time.time - _hostHeightAt) - Fields.Height(_scroll);
        _scroll.speed = _scrollSpeed * (1f + Mathf.Clamp(behind * 0.5f, -0.4f, 0.6f));
    }

    protected override void Flash() => _boss.DamageFlash();

    protected override void PlayDeath() => _behaviour.Death();
}

/// <summary>Vanilla picks and starts the attack in one step; split it so the pick can be announced.</summary>
[HarmonyPatch(typeof(TresAngustiasMasterBehaviour), nameof(TresAngustiasMasterBehaviour.LaunchRandomAction))]
internal static class TresAngustiasRandomActionPatch
{
    [HarmonyPrefix]
    private static bool Prefix(TresAngustiasMasterBehaviour __instance)
    {
        TresAngustiasEnemySyncHandler handler = __instance.GetComponent<TresAngustiasEnemySyncHandler>();
        if (handler == null || !EnemySyncManager.IsConnected) return true;
        if (!handler.IsFollowerCopy) __instance.LaunchActionFromBehaviourTree(__instance.GetNewAttack());
        return false;
    }
}

[HarmonyPatch(typeof(TresAngustiasMasterBehaviour), nameof(TresAngustiasMasterBehaviour.LaunchActionFromBehaviourTree))]
internal static class TresAngustiasLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(TresAngustiasMasterBehaviour __instance, MASTER_ANGUISH_ATTACKS atk)
    {
        TresAngustiasEnemySyncHandler handler = __instance.GetComponent<TresAngustiasEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}
