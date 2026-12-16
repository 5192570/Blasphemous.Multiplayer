using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.RangedBoomerang;
using Gameplay.GameControllers.Enemies.RangedBoomerang.Animator;
using Gameplay.GameControllers.Enemies.RangedBoomerang.Attack;
using Gameplay.GameControllers.Enemies.RangedBoomerang.IA;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using RangedBoomerangEnemy = Gameplay.GameControllers.Enemies.RangedBoomerang.RangedBoomerang;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the boomerang thrower (<see cref="RangedBoomerangEnemy"/>, prefabs
/// RangedBoomerang / EN17 and RangedBoomerang_Var / EV22).
///
/// The scene authority runs the vanilla tree (RangedBoomerang.asset): within ActivationDistance of a
/// target its vision cone sees (puppets too, <see cref="VisionConeRemotePlayerPatch"/>), throw when
/// the cooldown allows, else idle; out of range, wander (EN17) or stand (EV22). Distance, sight and
/// the throw all read Entity.Target live, which EnemySync points at the committed player.
///
/// The behaviour's own Update starts the tree once in range (Awaken) and counts the cooldown, and
/// RangedBoomerang.OnStart turns the component on, so followers keep it off. Followers walk/stop and
/// turn from snapshots (vanilla turns instantly, no turn clip) and replay each throw from the
/// EnemyAttack packet: ATTACK, whose clip event throws a local boomerang that flies out, brakes and
/// returns to where it was thrown. Its return raises RECOVER on that copy, as in vanilla. Each
/// boomerang only damages its own client's Penitent.
///
/// The throw aims at RangedBoomerangAttack.target, which only vanilla Attack() sets, so a follower
/// would throw at nothing; <see cref="RangedBoomerangAimPatch"/> aims a follower's throw at the
/// nearest player on the side it faces. The recover clip's exit turns toward the local Penitent;
/// online <see cref="RangedBoomerangRecoverExitTargetPatch"/> turns the authority toward its target
/// instead and leaves a follower's facing to the snapshots.
///
/// Hits flash (no hurt animation). Death is the vanilla DEATH bool, whose clip destroys the object.
/// EV22 is executable; online, execution is disabled until the execution chain is synced.
/// </summary>
public sealed class RangedBoomerangEnemySyncHandler : EnemySyncHandler
{
    private RangedBoomerangEnemy _thrower;
    private RangedBoomerangBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _thrower = Enemy as RangedBoomerangEnemy;
        if (_thrower == null) return;
        _behaviour = _thrower.Behaviour != null ? _thrower.Behaviour : _thrower.GetComponentInChildren<RangedBoomerangBehaviour>();
    }

    internal override bool IsWalking => _thrower != null && _thrower.Input != null && Mathf.Abs(_thrower.Input.HorizontalInput) > 0.01f;
    // No hurt animation, only a flash, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;

    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _thrower == null || _thrower.Status.Dead;

    internal override void OnSyncUpdate()
    {
        // RangedBoomerang.OnStart turns the behaviour on; a copy demoted before its Start ran
        // would otherwise run the tree as a follower.
        if (!_isAuthority && _behaviour != null && _behaviour.enabled) _behaviour.enabled = false;
    }

    internal override void SetAuthority(bool authority)
    {
        if (_thrower == null || _behaviour == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;

        if (!authority)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _thrower.Target = Core.Logic.Penitent.gameObject;
        }
        else if (wasFollower && !IsDead)
        {
            // The snapshots' WALK may still be held. Until its tree runs (vanilla starts it only once
            // a target is in range) nothing would lower it, and the copy would walk in place.
            _behaviour.StopMovement();
        }
        // The behaviour's own Update starts the tree once in range (Awaken) and counts the cooldown.
        _behaviour.enabled = authority;

        // A thrower that woke earlier and was a follower in between would otherwise stay stopped.
        if (authority && _behaviour.Awaken && !IsDead) _behaviour.StartBehaviour();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_thrower != null && target != null) _thrower.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_thrower == null || IsDead) return;
        _thrower.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
        if (_thrower.AnimatorInyector == null) return;
        if (walking) _thrower.AnimatorInyector.Walk();
        else _thrower.AnimatorInyector.Stop();
    }

    private void Face(EntityOrientation orientation)
    {
        // Vanilla LookAtTarget: an instant turn (facing and sprite flip), no turn clip.
        if (_thrower.Status.Orientation != orientation) _thrower.SetOrientation(orientation);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_thrower == null || _thrower.AnimatorInyector == null || IsDead) return false;

        // Vanilla Attack(): stop, face the target, ATTACK. A trigger raised while the previous
        // boomerang is still out waits for that recovery, as the authority's next throw did.
        if (_behaviour != null) _behaviour.StopMovement();
        Face((EntityOrientation)orientation);
        _replayingRemoteAttack = true;
        try
        {
            _thrower.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    /// <summary>
    /// Where this copy's boomerang flies. Follower: the nearest player on the side it faces.
    /// Authority: vanilla's target (set by Attack), unless that player left in the meantime.
    /// </summary>
    internal Transform ResolveAim(Transform vanillaTarget)
    {
        if (_thrower == null) return null;
        if (_isAuthority)
        {
            if (vanillaTarget != null && vanillaTarget.gameObject.activeInHierarchy) return vanillaTarget;
            if (_thrower.Target != null && _thrower.Target.activeInHierarchy) return _thrower.Target.transform;
            return Core.Logic.Penitent != null ? Core.Logic.Penitent.transform : null;
        }

        GameObject nearest = EnemyPlayerTargets.NearestPreferringFacing(_thrower.transform.position, _thrower.Status.Orientation);
        return nearest != null ? nearest.transform : null;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_thrower == null || IsDead || _thrower.ColorFlash == null) return;
        _thrower.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_thrower == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_thrower.ColorFlash != null) _thrower.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla RangedBoomerang.Damage on death: damage area off, then Behaviour.Death() (stop the
        // throw sound, stop, tree off, DEATH). The death clip's exit destroys the thrower.
        if (_thrower == null || _behaviour == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_thrower.DamageArea != null && _thrower.DamageArea.DamageAreaCollider != null)
            _thrower.DamageArea.DamageAreaCollider.enabled = false;
        _behaviour.Death();
    }
}

/// <summary>Authority: forwards each native throw to followers as an EnemyAttack packet.</summary>
[HarmonyLib.HarmonyPatch(typeof(RangedBoomerangAnimatorInyector), nameof(RangedBoomerangAnimatorInyector.Attack))]
internal static class RangedBoomerangAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(RangedBoomerangAnimatorInyector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

/// <summary>
/// The throw reads RangedBoomerangAttack.target, set only by vanilla Attack(), which a follower never
/// runs (it would throw at nothing and never recover). Online, synced throwers aim where their handler
/// says; offline and unsynced, vanilla.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(RangedBoomerangAttack), nameof(RangedBoomerangAttack.CurrentWeaponAttack))]
internal static class RangedBoomerangAimPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(RangedBoomerangAttack __instance)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return;
        RangedBoomerangEnemy thrower = __instance.GetComponentInParent<RangedBoomerangEnemy>();
        RangedBoomerangEnemySyncHandler handler = thrower == null ? null : thrower.GetComponent<RangedBoomerangEnemySyncHandler>();
        if (handler == null) return;
        Transform aim = handler.ResolveAim(__instance.target);
        if (aim != null) __instance.target = aim;
    }
}

/// <summary>
/// Vanilla turns the thrower toward the local Penitent when the recover clip ends. Online that is the
/// wrong player for the authority (its next throw turns back to its target) and on a follower it
/// fights the snapshot facing. The rest of the vanilla exit is kept.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(RangedBoomerangRecoverBehaviour), nameof(RangedBoomerangRecoverBehaviour.OnStateExit),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class RangedBoomerangRecoverExitTargetPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(RangedBoomerangRecoverBehaviour __instance, Animator animator)
    {
        if (!EnemySyncManager.IsConnected || __instance == null || animator == null) return true;
        RangedBoomerangEnemy thrower = __instance.RangedBoomerang != null
            ? __instance.RangedBoomerang
            : animator.GetComponentInParent<RangedBoomerangEnemy>();
        RangedBoomerangEnemySyncHandler handler = thrower == null ? null : thrower.GetComponent<RangedBoomerangEnemySyncHandler>();
        if (handler == null) return true;

        __instance.RangedBoomerang = thrower;
        thrower.IsAttacking = false;
        if (!handler.IsFollowerCopy && thrower.Behaviour != null && thrower.Target != null)
            thrower.Behaviour.LookAtTarget(thrower.Target.transform.position);
        return false;
    }
}
