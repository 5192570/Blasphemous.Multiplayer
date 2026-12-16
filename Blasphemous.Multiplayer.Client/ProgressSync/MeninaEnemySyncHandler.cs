using System.Collections.Generic;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Menina;
using Gameplay.GameControllers.Enemies.Menina.AI;
using Gameplay.GameControllers.Enemies.Menina.Animator;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using MeninaEnemy = Gameplay.GameControllers.Enemies.Menina.Menina;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Menina (<see cref="MeninaEnemy"/>, prefab Menina / EN15).
///
/// No tree: MeninaBehaviour and a code StateMachine run Backwards (dormant until it first hears a
/// player, then walks back to where it started), Chase (a player heard: step forward) and Attack (a
/// player seen: every AttackCooldown a smash or a quick single step forward or back). It never
/// turns. It senses only through its hearing and visual sensors, which react to the local
/// Penitent's collider alone, so the authority also drives PlayerHeard/PlayerSeen from puppets
/// (<see cref="EnemyRemotePerception"/>). Movement comes from the walk clips: MeninaWalkBehaviour
/// sets the NPC input while STEP_FWD or STEP_BCK is held.
///
/// Followers turn the behaviour and the state machine off and mirror SpecialState: 1 step forward,
/// 2 step back, 3 and 4 the quick single steps (vanilla plays them at 1.5x animator speed), 5 smash
/// (ATTACK). The follower's walk clips must not move it (the snapshots do), so MeninaWalkBehaviour is
/// skipped on followers (<see cref="MeninaFollowerWalkPatch"/>). The smash clip's AttackEvent hits
/// with the follower's weapon and spawns its own ground waves, which hit its local Penitent. Two
/// smashes are always at least AttackCooldown (1.75 s) of Idle apart, so a change of state is
/// enough to replay each one.
///
/// No hurt animation: hits blink. Death: the vanilla OnDeath handler (subscribed in an OnStart a
/// follower may never run) plays DEATH and turns the sprite's collider off; the handler does the
/// same once. The Death clip's exit destroys the Menina. Executable: online, execution is disabled
/// until the execution chain is synced. Not parryable.
/// </summary>
public sealed class MeninaEnemySyncHandler : EnemySyncHandler
{
    private const byte PresentationIdle = 0;
    private const byte PresentationStepForward = 1;
    private const byte PresentationStepBack = 2;
    private const byte PresentationQuickStepForward = 3;
    private const byte PresentationQuickStepBack = 4;
    private const byte PresentationSmash = 5;
    private const byte PresentationUnknown = 255;

    // MeninaBehaviour.SpeedUp / NormalSpeed.
    private const float QuickStepAnimatorSpeed = 1.5f;

    private static readonly int StepForwardHash = Animator.StringToHash("STEP_FWD");
    private static readonly int StepBackHash = Animator.StringToHash("STEP_BCK");
    private static readonly int AttackReadyStateHash = Animator.StringToHash("AttackReady");
    private static readonly int AttackStateHash = Animator.StringToHash("Attack");
    private static readonly int DeathStateHash = Animator.StringToHash("Death");

    // Animator instance ids of follower copies, read by the per-frame walk-clip guard.
    private static readonly HashSet<int> FollowerAnimatorIds = new HashSet<int>();

    private readonly EnemyRemotePerception _perception = new EnemyRemotePerception();
    private MeninaEnemy _menina;
    private MeninaBehaviour _behaviour;
    private int _animatorId;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _mirroredAwake;
    private byte _appliedState = PresentationUnknown;

    protected override void OnAttach()
    {
        _menina = Enemy as MeninaEnemy;
        if (_menina == null) return;
        _behaviour = _menina.EnemyBehaviour as MeninaBehaviour;
        if (_behaviour == null) _behaviour = _menina.GetComponent<MeninaBehaviour>();
        if (_menina.Animator != null) _animatorId = _menina.Animator.GetInstanceID();
    }

    internal static bool IsFollowerAnimator(Animator animator) =>
        FollowerAnimatorIds.Count > 0 && animator != null && FollowerAnimatorIds.Contains(animator.GetInstanceID());

    internal override bool IsWalking => false;
    // No hurt animation, only a blink, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    private bool IsDead => _menina == null || _menina.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _menina == null ? null : _menina.Animator;
            if (animator == null) return PresentationIdle;
            int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            if (current == AttackReadyStateHash || current == AttackStateHash) return PresentationSmash;
            bool quick = animator.speed > 1.01f;
            if (animator.GetBool(StepForwardHash)) return quick ? PresentationQuickStepForward : PresentationStepForward;
            if (animator.GetBool(StepBackHash)) return quick ? PresentationQuickStepBack : PresentationStepBack;
            return PresentationIdle;
        }
    }

    internal override void OnSyncUpdate()
    {
        // Authority, online: puppets in the hearing/visual sensors wake and draw it like the Penitent.
        if (!_isAuthority || _behaviour == null || IsDead || !EnemySyncManager.IsConnected) return;
        _perception.DrivePerception(_behaviour, out bool _, out bool _, out bool _);
    }

    internal override void OnAuthorityContextChanged(string reason)
    {
        _appliedState = PresentationUnknown;
    }

    internal override void SetAuthority(bool authority)
    {
        if (_menina == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        _appliedState = PresentationUnknown;

        if (authority)
        {
            FollowerAnimatorIds.Remove(_animatorId);
            if (wasFollower && !IsDead) ClearMirroredMotion();
        }
        else
        {
            if (_animatorId != 0) FollowerAnimatorIds.Add(_animatorId);
            _perception.ClearMirrors();
            // MeninaBehaviour.StopMovement needs the reference its OnStart sets, which a follower may
            // never have run: stop here directly.
            if (_menina.Inputs != null) _menina.Inputs.HorizontalInput = 0f;
            if (!IsDead && _menina.AnimatorInyector != null) _menina.AnimatorInyector.Stop();
            if (Core.Logic.Penitent != null) _menina.Target = Core.Logic.Penitent.gameObject;
        }

        bool run = authority && !IsDead;
        if (_behaviour != null) _behaviour.enabled = run;
        if (_menina.StateMachine != null) _menina.StateMachine.enabled = run;
    }

    /// <summary>
    /// A follower that becomes the authority still holds the last mirrored STEP bool and quick-step
    /// speed. Vanilla lowers them only from its awake states; a copy whose own state machine never
    /// woke would keep stepping (its walk clip moves it again once it is no longer a follower) with
    /// no ledge check. Lowered here, and a copy that mirrored the authority's movement is marked
    /// awake as that authority was, so it walks back to its start like vanilla when no one is near.
    /// </summary>
    private void ClearMirroredMotion()
    {
        if (_menina.Inputs != null) _menina.Inputs.HorizontalInput = 0f;
        if (_menina.Animator != null) _menina.Animator.speed = 1f;
        if (_menina.AnimatorInyector != null)
        {
            _menina.AnimatorInyector.Stop();
            _menina.AnimatorInyector.ResetAttackTrigger();
        }
        if (_mirroredAwake && _behaviour != null) _behaviour.IsAwake = true;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_menina != null && target != null) _menina.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_menina == null || IsDead) return;
        _menina.entityCurrentState = (EntityStates)state;
        // It never turns in vanilla; the facing is the authority's spawn facing.
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_menina.Status.Orientation != facing) _menina.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state > PresentationSmash || state == _appliedState) return;
        MeninaAnimatorInyector animator = _menina.AnimatorInyector;
        if (animator == null) return;

        byte previous = _appliedState;
        _appliedState = state;
        bool reset = previous == PresentationUnknown;
        // Vanilla only steps or smashes once awake.
        if (state != PresentationIdle) _mirroredAwake = true;

        // Vanilla Step(forward) cannot switch direction while the other bool is held (it clears the
        // new one again), so both are lowered first, as vanilla's StopMovement does between states.
        animator.Stop();
        if (state == PresentationStepForward || state == PresentationQuickStepForward) animator.Step(forward: true);
        else if (state == PresentationStepBack || state == PresentationQuickStepBack) animator.Step(forward: false);

        bool quick = state == PresentationQuickStepForward || state == PresentationQuickStepBack;
        if (_menina.Animator != null) _menina.Animator.speed = quick ? QuickStepAnimatorSpeed : 1f;

        if (state == PresentationSmash)
        {
            // On a reset the authority's smash is already under way; a late replay would hit late.
            if (!reset) animator.Attack();
        }
        else if (reset || previous == PresentationSmash)
        {
            // Drop a replayed trigger that has not fired yet.
            animator.ResetAttackTrigger();
        }
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_menina == null || IsDead) return;
        Blink();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_menina == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        // Vanilla Menina.Damage after the life change: blink, then Behaviour.Damage (a hurt sound
        // when the prefab enables it).
        Blink();
        if (_behaviour != null) _behaviour.Damage();
    }

    private void Blink()
    {
        if (_menina.DamageEffect != null) _menina.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyDeath()
    {
        // Vanilla MeninaBehaviour.OnDeath: normal speed, DEATH, the sprite's collider off. The Death
        // clip's exit destroys the Menina.
        if (_menina == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_menina.Inputs != null) _menina.Inputs.HorizontalInput = 0f;
        if (_menina.Animator != null) _menina.Animator.speed = 1f;
        if (_menina.SpriteRenderer != null)
        {
            BoxCollider2D spriteCollider = _menina.SpriteRenderer.GetComponent<BoxCollider2D>();
            if (spriteCollider != null) spriteCollider.enabled = false;
        }

        MeninaAnimatorInyector animator = _menina.AnimatorInyector;
        if (animator == null) return;
        animator.Stop();
        animator.ResetAttackTrigger();
        Animator unityAnimator = _menina.Animator;
        if (unityAnimator != null && unityAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == DeathStateHash) return;
        animator.Death();
    }

    private void OnDestroy()
    {
        FollowerAnimatorIds.Remove(_animatorId);
    }
}

/// <summary>
/// MeninaWalkBehaviour moves the Menina from its walk clips (NPC input while a STEP bool is held). A
/// follower takes its position from the snapshots, so the clip's own movement is skipped there.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(MeninaWalkBehaviour), nameof(MeninaWalkBehaviour.OnStateUpdate),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class MeninaFollowerWalkPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(Animator animator) => !MeninaEnemySyncHandler.IsFollowerAnimator(animator);
}
