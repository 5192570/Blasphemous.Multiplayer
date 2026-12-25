using DG.Tweening;
using Gameplay.GameControllers.Enemies.GhostKnight.AI;
using Gameplay.GameControllers.Enemies.GhostKnight.Animator;
using Gameplay.GameControllers.Enemies.GhostKnight.Attack;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the ghost knight (<see cref="Gameplay.GameControllers.Enemies.GhostKnight.GhostKnight"/>):
/// it fades in beside its target, lunges and fades out.
///
/// The authority runs vanilla. A follower's behaviour tree is stopped: it takes position and facing
/// from snapshots, and whether the knight is visible and lunging as SpecialState. Each copy's sword
/// hurts only its own Penitent. Parries are not shared.
/// </summary>
public sealed class GhostKnightEnemySyncHandler : EnemySyncHandler
{
    private Gameplay.GameControllers.Enemies.GhostKnight.GhostKnight _knight;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private const byte Visible = 1;
    private const byte Lunging = 2;
    private bool _shown;
    private bool _known;

    protected override void OnAttach() => _knight = Enemy as Gameplay.GameControllers.Enemies.GhostKnight.GhostKnight;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    private bool IsDead => _knight == null || _knight.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_knight == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        // Whatever was mirrored before may no longer match the copy.
        _known = false;
        if (!authority)
        {
            if (_knight.EnemyBehaviour != null) _knight.EnemyBehaviour.StopBehaviour();
            if (_knight.MotionLerper != null) _knight.MotionLerper.StopLerping();
            DOTween.Kill(_knight.transform);
        }
        else if (wasFollower && !IsDead)
        {
            IsLunging = false;
            if (_knight.EnemyBehaviour != null) _knight.EnemyBehaviour.StartBehaviour();
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_knight != null && target != null) _knight.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _knight.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_knight.Status.Orientation != facing) _knight.SetOrientation(facing);
    }

    internal override bool BlockFollowerBehaviourStart => true;
    internal bool IsLunging { get; private set; }

    internal override byte SpecialState
    {
        get
        {
            if (_knight == null || _knight.SpriteRenderer == null) return 0;
            int state = 0;
            if (_knight.SpriteRenderer.color.a > 0.5f) state |= Visible;
            if (_knight.MotionLerper != null && _knight.MotionLerper.IsLerping) state |= Lunging;
            return (byte)state;
        }
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || !(_knight.EnemyBehaviour is GhostKnightBehaviour behaviour)) return;

        bool lunging = (state & Lunging) != 0;
        if (lunging != IsLunging)
        {
            IsLunging = lunging;
            if (_knight.GhostSprites != null) _knight.GhostSprites.EnableGhostTrail = lunging;
            if (_knight.Audio != null)
            {
                if (lunging) _knight.Audio.Attack();
                else _knight.Audio.StopAttack();
            }
        }

        bool visible = (state & Visible) != 0;
        if ((_known && visible == _shown) || DOTween.IsTweening(_knight.SpriteRenderer)) return;
        _known = true;
        _shown = visible;
        if (visible)
        {
            behaviour.Appear(behaviour.TimeBecomeVisible);
            return;
        }
        GhostKnightAnimatorInyector inyector = _knight.GetComponentInChildren<GhostKnightAnimatorInyector>();
        if (inyector != null) inyector.AttackToIdle();
        behaviour.Disappear(behaviour.TimeBecomeInVisible);
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_knight.ColorFlash != null) _knight.ColorFlash.TriggerColorFlash();
        if (_knight.Audio != null) _knight.Audio.Damage();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_knight == null || _deathPlayed) return;
        _deathPlayed = true;
        IsLunging = false;
        if (_knight.EnemyBehaviour != null) _knight.EnemyBehaviour.StopBehaviour();
        if (_knight.MotionLerper != null) _knight.MotionLerper.StopLerping();
        DOTween.Kill(_knight.transform);
        if (_knight.DamageArea != null && _knight.DamageArea.DamageAreaCollider != null)
            _knight.DamageArea.DamageAreaCollider.enabled = false;
        if (_knight.GhostSprites != null) _knight.GhostSprites.EnableGhostTrail = false;
        if (_knight.Audio != null)
        {
            _knight.Audio.StopAttack();
            _knight.Audio.Death();
        }
        GhostKnightAnimatorInyector inyector = _knight.GetComponentInChildren<GhostKnightAnimatorInyector>();
        if (inyector != null) inyector.Death();
    }

    internal static GhostKnightEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<GhostKnightEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        GhostKnightEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>A follower starts no lunge, fade-out or knockback of its own.</summary>
[HarmonyPatch]
internal static class GhostKnightFollowerDecisionPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(GhostKnightAnimatorBridge), "Attack");
        yield return AccessTools.Method(typeof(GhostKnightAnimatorBridge), "Dissappear");
        yield return AccessTools.Method(typeof(GhostKnightBehaviour), "DamageDisplacement");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !GhostKnightEnemySyncHandler.IsFollower(__instance);
}

[HarmonyPatch(typeof(GhostKnightBehaviour), "OnDeathPlayer")]
internal static class GhostKnightPlayerDeathPatch
{
    [HarmonyPrefix]
    private static bool Prefix()
    {
        // Vanilla stops the knight for good when the local player dies; a partner may still be fighting.
        return !EnemySyncManager.IsConnected;
    }
}

/// <summary>Vanilla only hurts while its own lunge runs; a follower uses the authority's.</summary>
[HarmonyPatch(typeof(GhostKnightAttack), "AttackAreaOnStay")]
internal static class GhostKnightFollowerContactPatch
{
    private static readonly AccessTools.FieldRef<GhostKnightAttack, bool> Attacked =
        AccessTools.FieldRefAccess<GhostKnightAttack, bool>("_attacked");

    [HarmonyPrefix]
    private static bool Prefix(GhostKnightAttack __instance)
    {
        GhostKnightEnemySyncHandler handler = GhostKnightEnemySyncHandler.Of(__instance);
        if (handler == null || handler.IsAuthority) return true;
        if (handler.IsLunging && !Attacked(__instance))
        {
            Attacked(__instance) = true;
            __instance.CurrentWeaponAttack();
        }
        return false;
    }
}
