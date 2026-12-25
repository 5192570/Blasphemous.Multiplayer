using System.Collections;
using DG.Tweening;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the chained angels (<see cref="Gameplay.GameControllers.Enemies.ChainedAngel.ChainedAngel"/>):
/// an anchored chain body that lunges at a player.
///
/// The authority decides when to lunge. A follower's state machine is off: it replays each lunge at
/// the nearest player on the side the angel faces, so each copy's hit lands on its own Penitent.
/// The angel a processioner carries has no spawn point and stays unsynced.
/// </summary>
public sealed class ChainedAngelEnemySyncHandler : EnemySyncHandler
{
    private Gameplay.GameControllers.Enemies.ChainedAngel.ChainedAngel _angel;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _replaying;

    protected override void OnAttach() => _angel = Enemy as Gameplay.GameControllers.Enemies.ChainedAngel.ChainedAngel;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    private bool IsDead => _angel == null || _angel.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_angel == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        if (_angel.StateMachine != null) _angel.StateMachine.enabled = authority && !IsDead;
        if (!authority) StopLunge();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_angel != null && target != null) _angel.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _angel.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_angel.Status.Orientation != facing) _angel.SetOrientation(facing);
    }

    internal override bool IsReplayingRemoteAttack => _replaying;
    internal override bool HoldsFollowerPosition =>
        _angel != null && _angel.BodyChainMaster != null && _angel.BodyChainMaster.IsAttacking;

    private void StopLunge()
    {
        if (_angel.BodyChainMaster == null) return;
        _angel.BodyChainMaster.ForceStopAttack();
        // The lunge tweens target the transform, which the game's own stop does not kill.
        DOTween.Kill(_angel.BodyChainMaster.transform);
    }

    internal override byte SpecialState =>
        _angel != null && _angel.FloatingMotion != null && _angel.FloatingMotion.IsFloating ? (byte)1 : (byte)0;

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (!_isAuthority && !IsDead && _angel.FloatingMotion != null) _angel.FloatingMotion.IsFloating = state == 1;
    }

    internal bool Lunge(BodyChainMaster chain, Vector2 offset, System.Action beforeStrike)
    {
        if (_angel == null || _angel.Target == null) return false;
        chain.StartCoroutine(LungeSequence(chain, _angel.Target.transform.position + (Vector3)offset, beforeStrike));
        return true;
    }

    private static IEnumerator LungeSequence(BodyChainMaster chain, Vector3 aim, System.Action beforeStrike)
    {
        chain.IsAttacking = true;
        float range = 1f;
        foreach (BodyChainLink link in chain.links)
        {
            range += link.distance * 2f;
            if (link.fixedPoint) break;
        }
        range = Mathf.Min(range, chain.maxAttackDistance);
        Vector3 direction = (aim - chain.transform.position).normalized;
        yield return chain.transform.DOMove(chain.transform.position - direction, 0.4f).SetEase(Ease.OutCubic).WaitForCompletion();
        beforeStrike?.Invoke();
        yield return chain.transform.DOPunchPosition(direction * range, chain.attackDuration, 2, 0.1f).WaitForCompletion();
        chain.IsAttacking = false;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _angel.Behaviour == null || _angel.BodyChainMaster == null) return false;
        GameObject aim = EnemyPlayerTargets.NearestPreferringFacing(_angel.transform.position, (EntityOrientation)orientation);
        if (aim == null) return false;
        _angel.Target = aim;
        _replaying = true;
        try
        {
            _angel.BodyChainMaster.SnakeAttack(_angel.Behaviour.AttackOffsetPosition);
            if (_angel.Audio != null) _angel.Audio.PlayAttack();
        }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_angel.DamageEffect != null) _angel.DamageEffect.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_angel == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_angel.StateMachine != null) _angel.StateMachine.enabled = false;
        StopLunge();
        if (_angel.DamageArea != null && _angel.DamageArea.DamageAreaCollider != null)
            _angel.DamageArea.DamageAreaCollider.enabled = false;
        if (_angel.AnimatorInjector != null) _angel.AnimatorInjector.Death();
    }

    internal static ChainedAngelEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<ChainedAngelEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        ChainedAngelEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>
/// Vanilla lunges at the local Penitent. Online the lunge is run here with the same tweens, aimed at
/// the angel's chosen target, and the authority announces it.
/// </summary>
[HarmonyPatch(typeof(BodyChainMaster), nameof(BodyChainMaster.SnakeAttack))]
internal static class ChainedAngelLungePatch
{
    [HarmonyPrefix]
    private static bool Prefix(BodyChainMaster __instance, Vector2 offset, System.Action callback)
    {
        ChainedAngelEnemySyncHandler handler = ChainedAngelEnemySyncHandler.Of(__instance);
        if (handler == null) return true;
        if (!handler.IsAuthority && !handler.IsReplayingRemoteAttack) return false;
        if (!handler.Lunge(__instance, offset, callback)) return true;
        EnemyAttackRelay.NotifyIfAuthority(__instance);
        return false;
    }
}
