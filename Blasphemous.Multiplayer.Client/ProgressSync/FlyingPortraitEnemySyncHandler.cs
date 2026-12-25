using DG.Tweening;
using Gameplay.GameControllers.Enemies.FlyingPortrait.AI;
using Gameplay.GameControllers.Enemies.FlyingPortrait.Animator;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the flying portrait (<see cref="Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait"/>):
/// it hangs on a wall, drops off when it senses a player, chases and strikes.
///
/// The authority runs vanilla and also senses remote players. A follower takes position and facing
/// from snapshots, its awake and contact-damage flags as SpecialState, and replays each attack. Each
/// copy's hit lands only on its own Penitent. Execution is off online; parries are not shared.
/// </summary>
public sealed class FlyingPortraitEnemySyncHandler : EnemySyncHandler
{
    private Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait _portrait;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private const byte Awake = 1;
    private const byte Contact = 2;
    private readonly EnemyRemotePerception _perception = new EnemyRemotePerception();
    private bool _released;
    private bool _replaying;

    protected override void OnAttach() => _portrait = Enemy as Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    private bool IsDead => _portrait == null || _portrait.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_portrait == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        if (!authority)
        {
            _perception.ClearMirrors();
            if (_portrait.StateMachine != null) _portrait.StateMachine.enabled = false;
            DOTween.Kill(_portrait.transform);
        }
        else if (wasFollower && !IsDead && _portrait.StateMachine != null)
            _portrait.StateMachine.enabled = true;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_portrait != null && target != null) _portrait.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _portrait.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_portrait.Status.Orientation != facing) _portrait.SetOrientation(facing);
    }

    internal override bool DisableExecutionOnline => true;
    internal override bool IsReplayingRemoteAttack => _replaying;

    internal override void OnSyncUpdate()
    {
        if (!_isAuthority || IsDead || !EnemySyncManager.IsConnected || _portrait.Behaviour == null) return;
        _perception.DrivePerception(_portrait.Behaviour, out _, out _, out _);
    }

    internal override byte SpecialState
    {
        get
        {
            if (_portrait == null || _portrait.Behaviour == null) return 0;
            int state = 0;
            if (_portrait.Behaviour.IsAwake) state |= Awake;
            if (_portrait.DamageByContact) state |= Contact;
            return (byte)state;
        }
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || _portrait.Behaviour == null) return;
        if ((state & Awake) != 0 && !_released && !_portrait.Behaviour.IsAwake && _portrait.AnimatorInjector != null)
        {
            // The release clip's event makes it hittable.
            _released = true;
            _portrait.AnimatorInjector.UnHang();
        }
        if (_portrait.Behaviour.IsAwake) _portrait.DamageByContact = (state & Contact) != 0;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _portrait.AnimatorInjector == null) return false;
        _replaying = true;
        try { _portrait.AnimatorInjector.Attack(); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_portrait.ColorFlash != null) _portrait.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_portrait == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_portrait.StateMachine != null) _portrait.StateMachine.enabled = false;
        DOTween.Kill(_portrait.transform);
        if (_portrait.DamageArea != null && _portrait.DamageArea.DamageAreaCollider != null)
            _portrait.DamageArea.DamageAreaCollider.enabled = false;
        _portrait.DamageByContact = false;
        if (_portrait.AnimatorInjector == null) return;
        _portrait.AnimatorInjector.ResetAttack();
        _portrait.AnimatorInjector.Death();
    }

    internal static FlyingPortraitEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<FlyingPortraitEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        FlyingPortraitEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>A follower picks no state.</summary>
[HarmonyPatch]
internal static class FlyingPortraitFollowerBehaviourPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(FlyingPortraitBehaviour), "OnUpdate");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !FlyingPortraitEnemySyncHandler.IsFollower(__instance);
}

[HarmonyPatch(typeof(FlyingPortraitAnimator), "Attack")]
internal static class FlyingPortraitAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(Component __instance)
    {
        EnemyAttackRelay.NotifyIfAuthority(__instance);
    }
}

/// <summary>Vanilla chases and faces the local Penitent; online the authority uses its chosen target.</summary>
internal static class FlyingPortraitTarget
{
    internal static readonly AccessTools.FieldRef<FlyingPortraitAttackState, Transform> Chased =
        AccessTools.FieldRefAccess<FlyingPortraitAttackState, Transform>("_target");
    internal static readonly AccessTools.FieldRef<FlyingPortraitAttackState, Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait> Owner =
        AccessTools.FieldRefAccess<FlyingPortraitAttackState, Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait>("_flyingPortrait");

    internal static Transform Of(FlyingPortraitAttackState state)
    {
        Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait portrait = Owner(state);
        FlyingPortraitEnemySyncHandler handler = FlyingPortraitEnemySyncHandler.Of(portrait);
        return handler == null || portrait.Target == null ? null : portrait.Target.transform;
    }
}

[HarmonyPatch(typeof(FlyingPortraitAttackState), "Update")]
internal static class FlyingPortraitChasePatch
{
    [HarmonyPrefix]
    private static void Prefix(FlyingPortraitAttackState __instance)
    {
        Transform target = FlyingPortraitTarget.Of(__instance);
        if (target != null) FlyingPortraitTarget.Chased(__instance) = target;
    }
}

[HarmonyPatch(typeof(FlyingPortraitAttackState), "SetOrientation")]
internal static class FlyingPortraitFacingPatch
{
    [HarmonyPrefix]
    private static bool Prefix(FlyingPortraitAttackState __instance)
    {
        Transform target = FlyingPortraitTarget.Of(__instance);
        if (target == null) return true;
        Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait portrait = FlyingPortraitTarget.Owner(__instance);
        if (!portrait.IsAttacking)
        {
            float offset = portrait.Status.Orientation == EntityOrientation.Left ? -0.1f : 0.1f;
            portrait.SetOrientation(target.position.x + offset > portrait.transform.position.x
                ? EntityOrientation.Right : EntityOrientation.Left);
        }
        return false;
    }
}
