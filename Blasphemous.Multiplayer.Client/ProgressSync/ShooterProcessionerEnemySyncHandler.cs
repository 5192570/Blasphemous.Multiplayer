using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Processioner;
using Gameplay.GameControllers.Enemies.Processioner.AI;
using Gameplay.GameControllers.Enemies.Processioner.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the shooting processioners (<see cref="ShooterProcessioner"/>, EN16 and the
/// angel variation EV23).
///
/// The authority runs vanilla: it paces and shoots at its target. A follower's behaviour update is
/// skipped; it takes position and facing from snapshots, the BACK and CHARGING clip flags as
/// SpecialState, and replays each shot at the nearest player on the side it faces.
///
/// Vanilla applies contact damage to Enemy.Target, which online can be a remote player's puppet.
/// Contact is always resolved against the local Penitent instead, on every copy.
/// </summary>
public sealed class ShooterProcessionerEnemySyncHandler : EnemySyncHandler
{
    private const byte Backward = 1;
    private const byte Charging = 2;
    private static readonly int BackBool = Animator.StringToHash("BACK");
    private static readonly int ChargingBool = Animator.StringToHash("CHARGING");
    private static readonly int ShootTrigger = Animator.StringToHash("SHOOT");

    private ShooterProcessioner _walker;
    private bool _isAuthority = true;
    private bool _replaying;
    private bool _deathPlayed;
    private float _contactTime;

    protected override void OnAttach() => _walker = Enemy as ShooterProcessioner;

    internal override bool IsWalking => _walker != null && _walker.Input != null && Mathf.Abs(_walker.Input.HorizontalInput) > 0.01f;
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replaying;
    internal bool IsAuthority => _isAuthority;

    private bool IsDead => _walker == null || _walker.Status.Dead;

    private ShooterProcessionerAnimator Inyector => _walker == null ? null : _walker.ProcessionerAnimator as ShooterProcessionerAnimator;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _walker == null ? null : _walker.Animator;
            if (animator == null) return 0;
            int state = 0;
            if (animator.GetBool(BackBool)) state |= Backward;
            if (animator.GetBool(ChargingBool)) state |= Charging;
            return (byte)state;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        if (authority && wasFollower && !IsDead)
        {
            // A replayed shot waits for the shooting coroutine, which only ran on the old authority.
            if (_walker.Animator != null) _walker.Animator.SetBool(ChargingBool, false);
            _walker.IsAttacking = false;
        }
        if (authority || _walker == null || _walker.Behaviour == null) return;
        _walker.Behaviour.StopAllCoroutines();
        if (_walker.Input != null) _walker.Input.HorizontalInput = 0f;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_walker != null && target != null) _walker.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _walker.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_walker.Status.Orientation != facing) _walker.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || _walker.Animator == null) return;
        _walker.Animator.SetBool(BackBool, (state & Backward) != 0);
        bool charging = (state & Charging) != 0;
        if (!charging && _walker.Animator.GetBool(ChargingBool)) _walker.Animator.SetBool(ChargingBool, false);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || Inyector == null) return false;
        GameObject aim = EnemyPlayerTargets.NearestPreferringFacing(_walker.transform.position, (EntityOrientation)orientation);
        if (aim != null) _walker.Target = aim;
        _replaying = true;
        try { Inyector.Shoot(); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (!IsDead && _walker.ColorFlash != null) _walker.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death clip's event deactivates the object.
        if (_walker == null || _deathPlayed || Inyector == null) return;
        _deathPlayed = true;
        if (_walker.Behaviour != null) _walker.Behaviour.StopAllCoroutines();
        if (_walker.DamageArea != null && _walker.DamageArea.DamageAreaCollider != null)
            _walker.DamageArea.DamageAreaCollider.enabled = false;
        if (_walker.Animator != null) _walker.Animator.ResetTrigger(ShootTrigger);
        Inyector.Death();
    }

    internal void NoteNativeDeath() => _deathPlayed = true;

    /// <summary>The follower's share of vanilla's contact damage loop.</summary>
    internal void FollowerContact()
    {
        if (IsDead || _walker.ContactDamage == null || !_walker.ContactDamage.IsTargetOverlapped || Core.Logic.Penitent == null)
        {
            _contactTime = 0f;
            return;
        }
        _contactTime += Time.deltaTime;
        if (_contactTime < 0.1f) return;
        _contactTime = 0f;
        _walker.ContactDamage.EntityContactDamage(Core.Logic.Penitent);
    }

    internal static ShooterProcessionerEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<ShooterProcessionerEnemySyncHandler>();
    }
}

[HarmonyPatch(typeof(ShooterProcessionerBehaviour), nameof(ShooterProcessionerBehaviour.OnUpdate))]
internal static class ShooterProcessionerFollowerUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(ShooterProcessionerBehaviour __instance)
    {
        ShooterProcessionerEnemySyncHandler handler = ShooterProcessionerEnemySyncHandler.Of(__instance);
        if (handler == null || handler.IsAuthority) return true;
        handler.FollowerContact();
        return false;
    }
}

/// <summary>Authority: contact damage resolves against the local Penitent, not the committed puppet.</summary>
[HarmonyPatch(typeof(ProcessionerBehaviour), nameof(ProcessionerBehaviour.OnUpdate))]
internal static class ShooterProcessionerContactPatch
{
    [HarmonyPrefix]
    private static void Prefix(ProcessionerBehaviour __instance, out GameObject __state)
    {
        __state = null;
        ShooterProcessionerEnemySyncHandler handler = ShooterProcessionerEnemySyncHandler.Of(__instance);
        if (handler == null || Core.Logic.Penitent == null) return;
        __state = handler.Enemy.Target;
        handler.Enemy.Target = Core.Logic.Penitent.gameObject;
    }

    [HarmonyPostfix]
    private static void Postfix(ProcessionerBehaviour __instance, GameObject __state)
    {
        if (__state == null) return;
        ShooterProcessionerEnemySyncHandler handler = ShooterProcessionerEnemySyncHandler.Of(__instance);
        if (handler != null) handler.Enemy.Target = __state;
    }
}

[HarmonyPatch(typeof(ShooterProcessionerAnimator), nameof(ShooterProcessionerAnimator.Shoot))]
internal static class ShooterProcessionerAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(ShooterProcessionerAnimator __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

[HarmonyPatch(typeof(ShooterProcessioner), nameof(ShooterProcessioner.Damage), new[] { typeof(Hit) })]
internal static class ShooterProcessionerNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(ShooterProcessioner __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<ShooterProcessionerEnemySyncHandler>()?.NoteNativeDeath();
    }
}
