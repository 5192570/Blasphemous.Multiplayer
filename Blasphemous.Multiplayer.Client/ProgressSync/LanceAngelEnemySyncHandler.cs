using Gameplay.GameControllers.Enemies.LanceAngel.AI;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the lance angels (<see cref="Gameplay.GameControllers.Enemies.LanceAngel.LanceAngel"/>):
/// they hover near a player, swing round a spline and dash.
///
/// The authority runs vanilla. A follower's state machine is off: it takes position and facing from
/// snapshots and the wind-up and attack flags as SpecialState. Each dash is replayed with the game's
/// own dash, during which the copy moves itself, so its hit lands on its own Penitent. Parries are
/// not shared.
/// </summary>
public sealed class LanceAngelEnemySyncHandler : EnemySyncHandler
{
    private Gameplay.GameControllers.Enemies.LanceAngel.LanceAngel _angel;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private const byte WindingUp = 1;
    private const byte Attacking = 2;
    private static readonly int AttackingBool = Animator.StringToHash("ATTACKING");
    private byte _mirrored;
    private bool _replaying;
    private float _dashEnd;

    protected override void OnAttach() => _angel = Enemy as Gameplay.GameControllers.Enemies.LanceAngel.LanceAngel;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    private bool IsDead => _angel == null || _angel.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_angel == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        _mirrored = 0;
        _dashEnd = 0f;
        // A dash or wind-up under the previous role must not carry over.
        if (_angel.IsAttacking && _angel.DashAttack != null) _angel.DashAttack.StopDash(_angel.transform);
        if (!IsDead && _angel.Animator != null && _angel.Animator.GetBool(AttackingBool) && _angel.AnimatorInjector != null)
        {
            _angel.AnimatorInjector.StopAttack();
            if (_angel.GhostSprites != null) _angel.GhostSprites.EnableGhostTrail = false;
        }
        if (_angel.StateMachine != null) _angel.StateMachine.enabled = authority && !IsDead;
        if (authority && wasFollower && _angel.Behaviour != null)
        {
            _angel.Behaviour.IsRepositioning = false;
        }
        else if (!authority && _angel.Behaviour != null)
        {
            _angel.Behaviour.StopAllCoroutines();
            if (_angel.MotionLerper != null) _angel.MotionLerper.StopLerping();
        }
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
    internal override bool HoldsFollowerPosition => Time.time < _dashEnd;

    internal override void OnSyncUpdate()
    {
        // The hover only moves the sprite.
        if (!_isAuthority && !IsDead && _angel.Behaviour != null) _angel.Behaviour.Floating();
    }

    internal override byte SpecialState
    {
        get
        {
            if (_angel == null || _angel.Behaviour == null || _angel.Animator == null) return 0;
            int state = 0;
            if (_angel.Behaviour.IsRepositioning) state |= WindingUp;
            if (_angel.Animator.GetBool(AttackingBool)) state |= Attacking;
            return (byte)state;
        }
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state == _mirrored || _angel.AnimatorInjector == null) return;
        int rose = state & ~_mirrored;
        int fell = _mirrored & ~state;
        _mirrored = state;
        if ((rose & WindingUp) != 0)
        {
            _angel.AnimatorInjector.AttackReady();
            if (_angel.GhostSprites != null) _angel.GhostSprites.EnableGhostTrail = true;
        }
        if ((fell & (Attacking | WindingUp)) != 0 && state == 0)
        {
            _angel.AnimatorInjector.StopAttack();
            if (_angel.GhostSprites != null) _angel.GhostSprites.EnableGhostTrail = false;
        }
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _angel.Behaviour == null || _angel.DashAttack == null || _angel.AnimatorInjector == null) return false;
        GameObject aim = EnemyPlayerTargets.NearestPreferringFacing(_angel.transform.position, (EntityOrientation)orientation);
        if (aim == null) return false;
        _angel.Target = aim;
        _replaying = true;
        try
        {
            _angel.AnimatorInjector.AttackStart();
            _angel.Behaviour.Dash();
            _dashEnd = Time.time + _angel.DashAttack.dashDuration;
        }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_angel.ColorFlash != null) _angel.ColorFlash.TriggerColorFlash();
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
        _dashEnd = 0f;
        if (_angel.StateMachine != null) _angel.StateMachine.enabled = false;
        if (_angel.Behaviour != null) _angel.Behaviour.StopAllCoroutines();
        if (_angel.DashAttack != null) _angel.DashAttack.StopDash(_angel.transform);
        if (_angel.MotionLerper != null) _angel.MotionLerper.StopLerping();
        if (_angel.DamageArea != null && _angel.DamageArea.DamageAreaCollider != null)
            _angel.DamageArea.DamageAreaCollider.enabled = false;
        if (_angel.GhostSprites != null) _angel.GhostSprites.EnableGhostTrail = false;
        if (_angel.AnimatorInjector != null) _angel.AnimatorInjector.Death();
    }

    internal static LanceAngelEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<LanceAngelEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        LanceAngelEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>A follower is not pushed: the snapshots move it.</summary>
[HarmonyPatch]
internal static class LanceAngelFollowerKnockbackPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(LanceAngelBehaviour), "HurtDisplacement");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !LanceAngelEnemySyncHandler.IsFollower(__instance);
}

/// <summary>The authority announces each dash; a follower dashes only when told to, not from its clips.</summary>
[HarmonyPatch(typeof(LanceAngelBehaviour), "Dash")]
internal static class LanceAngelDashSyncPatch
{
    [HarmonyPrefix]
    private static bool Prefix(LanceAngelBehaviour __instance)
    {
        LanceAngelEnemySyncHandler handler = LanceAngelEnemySyncHandler.Of(__instance);
        return handler == null || handler.IsAuthority || handler.IsReplayingRemoteAttack;
    }

    [HarmonyPostfix]
    private static void Postfix(LanceAngelBehaviour __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}
