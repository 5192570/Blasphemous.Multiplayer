using Gameplay.GameControllers.Enemies.HomingTurret.AI;
using Gameplay.GameControllers.Enemies.HomingTurret.Attack;
using Gameplay.GameControllers.Entities.StateMachine;
using Gameplay.GameControllers.Enemies.Projectiles;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the homing turrets (<see cref="Gameplay.GameControllers.Enemies.HomingTurret.HomingTurret"/>).
///
/// The authority decides, against its chosen player. A follower takes the appear and charge flags
/// as SpecialState; releasing the charge fires from its own clip, at the nearest player on the side
/// it faces. Each copy's projectile homes and hurts as the game does locally.
/// </summary>
public sealed class HomingTurretEnemySyncHandler : EnemySyncHandler
{
    private Gameplay.GameControllers.Enemies.HomingTurret.HomingTurret _turret;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private const byte Appeared = 1;
    private const byte Holding = 2;
    private static readonly int HoldBool = Animator.StringToHash("HOLD");
    private byte _mirrored;

    protected override void OnAttach() => _turret = Enemy as Gameplay.GameControllers.Enemies.HomingTurret.HomingTurret;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    private bool IsDead => _turret == null || _turret.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_turret == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        _mirrored = authority ? (byte)0 : SpecialState;
        if (authority && wasFollower && !IsDead && _turret.Animator != null && _turret.Animator.GetBool(HoldBool) &&
            _turret.AnimationInyector != null) _turret.AnimationInyector.ReleaseAttack();
        StateMachine machine = _turret.GetComponentInChildren<StateMachine>();
        if (machine != null) machine.enabled = authority && !IsDead;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_turret != null && target != null) _turret.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _turret.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_turret.Status.Orientation != facing) _turret.SetOrientation(facing);
    }

    internal bool Spawned { get; set; }

    internal GameObject Aim()
    {
        if (_turret == null) return null;
        if (_isAuthority) return _turret.Target;
        return EnemyPlayerTargets.NearestPreferringFacing(_turret.transform.position, _turret.Status.Orientation);
    }

    internal override byte SpecialState
    {
        get
        {
            if (_turret == null || _turret.Animator == null) return 0;
            int state = Spawned ? Appeared : 0;
            if (_turret.Animator.GetBool(HoldBool)) state |= Holding;
            return (byte)state;
        }
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state == _mirrored || _turret.AnimationInyector == null) return;
        int rose = state & ~_mirrored;
        int fell = _mirrored & ~state;
        _mirrored = state;
        Spawned = (state & Appeared) != 0;
        if ((rose & Appeared) != 0) _turret.AnimationInyector.Spawn();
        if ((rose & Holding) != 0) _turret.AnimationInyector.ChargeAttack();
        if ((fell & Holding) != 0) _turret.AnimationInyector.ReleaseAttack();
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_turret.AnimationInyector != null) _turret.AnimationInyector.Damage();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_turret == null || _deathPlayed) return;
        _deathPlayed = true;
        StateMachine machine = _turret.GetComponentInChildren<StateMachine>();
        if (machine != null) machine.enabled = false;
        if (_turret.DamageArea != null && _turret.DamageArea.DamageAreaCollider != null)
            _turret.DamageArea.DamageAreaCollider.enabled = false;
        EnemyBarrier barrier = _turret.GetComponentInChildren<EnemyBarrier>();
        if (barrier != null) barrier.gameObject.SetActive(false);
        if (_turret.Audio != null) _turret.Audio.StopIdle();
        if (_turret.AnimationInyector == null) return;
        _turret.AnimationInyector.Death();
    }

    internal static HomingTurretEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<HomingTurretEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        HomingTurretEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>A follower detects nothing.</summary>
[HarmonyPatch]
internal static class HomingTurretFollowerUpdatePatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(HomingTurretBehaviour), "OnUpdate");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !HomingTurretEnemySyncHandler.IsFollower(__instance);
}

/// <summary>Vanilla watches, faces and shoots the local Penitent only.</summary>
internal static class HomingTurretTarget
{
    internal static Transform Of(Component component)
    {
        HomingTurretEnemySyncHandler handler = HomingTurretEnemySyncHandler.Of(component);
        GameObject target = handler == null ? null : handler.Aim();
        return target == null ? null : target.transform;
    }
}

[HarmonyPatch(typeof(HomingTurretBehaviour), "get_CanSeeTarget")]
internal static class HomingTurretSightPatch
{
    [HarmonyPrefix]
    private static bool Prefix(HomingTurretBehaviour __instance, ref bool __result)
    {
        Transform target = HomingTurretTarget.Of(__instance);
        Gameplay.GameControllers.Enemies.HomingTurret.HomingTurret turret = __instance.GetComponentInParent<Gameplay.GameControllers.Enemies.HomingTurret.HomingTurret>();
        if (target == null || turret == null || turret.Vision == null) return true;
        __result = turret.Vision.CanSeeTarget(target, "Penitent");
        return false;
    }
}

[HarmonyPatch(typeof(HomingTurretBehaviour), "GetOrientationToTarget")]
internal static class HomingTurretFacingPatch
{
    [HarmonyPrefix]
    private static bool Prefix(HomingTurretBehaviour __instance, ref int __result)
    {
        Transform target = HomingTurretTarget.Of(__instance);
        if (target == null) return true;
        __result = (int)Mathf.Sign(target.position.x - __instance.transform.position.x);
        return false;
    }
}

[HarmonyPatch(typeof(HomingTurretAttack), "FireProjectileToPenitent")]
internal static class HomingTurretShotPatch
{
    [HarmonyPrefix]
    private static bool Prefix(HomingTurretAttack __instance, ref HomingProjectile __result)
    {
        Transform target = HomingTurretTarget.Of(__instance);
        if (target == null) return true;
        __result = __instance.FireProjectileToTarget(target.position);
        return false;
    }
}

[HarmonyPatch(typeof(HomingTurretBehaviour), "Spawn")]
internal static class HomingTurretSpawnPatch
{
    [HarmonyPostfix]
    private static void Postfix(HomingTurretBehaviour __instance)
    {
        HomingTurretEnemySyncHandler handler = HomingTurretEnemySyncHandler.Of(__instance);
        if (handler != null && handler.IsAuthority) handler.Spawned = true;
    }
}
