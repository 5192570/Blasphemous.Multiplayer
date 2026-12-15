using Blasphemous.Multiplayer.Client.Network;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Jumper;
using Gameplay.GameControllers.Enemies.Jumper.AI;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Jumper class (spawn targets jumper and jumperb share it).
///
/// The Jumper has no behaviour tree. JumperBehaviour.OnUpdate plays JumpReady when Enemy.Target is
/// within ActivationDistance and 2 units of height; the JumpReady exit sets the input toward the
/// target and presses jump, and physics does the rest. GetTarget reads Enemy.Target, which EnemySync
/// points at the nearest player, so remote players already trigger jumps on the authority.
///
/// Its animator (Idle → JumpReady → JumpAscending; JumpMax → JumpDescending → Landing → Idle) is
/// partly driven by physics: JumperAnimator.OnUpdate plays JumpMax when VSpeed drops and Landing
/// once grounded. Followers therefore have the controller and JumperAnimator disabled, take position
/// from snapshots, and receive the authority's jump phase as SpecialState, played with
/// Animator.Play. The follower's own Status.IsGrounded follows the phase, so its attack area
/// (vanilla: hits only while airborne) and the ascending-state hit damage the follower's local
/// Penitent the way the authority's copy would.
/// </summary>
public sealed class JumperEnemySyncHandler : EnemySyncHandler
{
    private const byte PhaseIdle = 0;
    private const byte PhaseReady = 1;
    private const byte PhaseAscending = 2;
    private const byte PhaseMax = 3;
    private const byte PhaseDescending = 4;
    private const byte PhaseLanding = 5;

    private static readonly string[] PhaseStates = { "Idle", "JumpReady", "JumpAscending", "JumpMax", "JumpDescending", "Landing" };
    private static readonly int[] PhaseHashes =
    {
        Animator.StringToHash("Idle"), Animator.StringToHash("JumpReady"), Animator.StringToHash("JumpAscending"),
        Animator.StringToHash("JumpMax"), Animator.StringToHash("JumpDescending"), Animator.StringToHash("Landing"),
    };
    private static readonly int DeathStateHash = Animator.StringToHash("Death");

    private Jumper _jumper;
    private JumperBehaviour _behaviour;
    private bool _isAuthority = true;
    private byte _appliedPhase = PhaseIdle;

    // [JumperDiag] bookkeeping (EnemyDiagnostics.EnableJumperDiagnostics).
    private byte _diagLastPhase = byte.MaxValue;
    private float _diagTrailUntil;
    private float _diagNextTrail;

    protected override void OnAttach()
    {
        _jumper = Enemy as Jumper;
        _behaviour = _jumper == null ? null : _jumper.GetComponentInChildren<JumperBehaviour>(true);
    }

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;

    private bool IsDead => _jumper == null || _jumper.Status.Dead;

    internal override byte SpecialState => CurrentAnimatorPhase(out _);

    private byte CurrentAnimatorPhase(out string stateName)
    {
        stateName = "none";
        Animator animator = _jumper == null ? null : _jumper.Animator;
        if (animator == null) return PhaseIdle;
        int hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        for (byte phase = 0; phase < PhaseHashes.Length; phase++)
        {
            if (PhaseHashes[phase] != hash) continue;
            stateName = PhaseStates[phase];
            return phase;
        }
        stateName = hash == DeathStateHash ? "Death" : "other:" + hash;
        return PhaseIdle;
    }

    internal override void OnSyncUpdate()
    {
        if (!EnemyDiagnostics.EnableJumperDiagnostics || _jumper == null || !EnemySyncManager.IsConnected) return;

        if (_isAuthority)
        {
            byte phase = CurrentAnimatorPhase(out string stateName);
            if (phase == _diagLastPhase) return;
            _diagLastPhase = phase;
            float vSpeed = _jumper.Controller != null && _jumper.Controller.PlatformCharacterPhysics != null ? _jumper.Controller.PlatformCharacterPhysics.VSpeed : 0f;
            SharedDiagnosticLogger.Info($"[JumperDiag] AUTH phase={PhaseStates[phase]} anim={stateName} pos={_jumper.transform.position} vSpeed={vSpeed:0.00} grounded={_jumper.Status.IsGrounded} t={Time.realtimeSinceStartup:0.000}");
            return;
        }

        // Follower: trail the root position for 1.5 s after each applied phase change.
        if (Time.realtimeSinceStartup > _diagTrailUntil || Time.realtimeSinceStartup < _diagNextTrail) return;
        _diagNextTrail = Time.realtimeSinceStartup + 0.1f;
        CurrentAnimatorPhase(out string followerState);
        SharedDiagnosticLogger.Info($"[JumperDiag] FOLLOW trail anim={followerState} pos={_jumper.transform.position} t={Time.realtimeSinceStartup:0.000}");
    }

    internal override void SetAuthority(bool authority)
    {
        if (_jumper == null) return;
        _isAuthority = authority;

        if (_behaviour != null)
        {
            if (!authority)
            {
                _behaviour.StopMovement();
                _behaviour.IsJumping = false;
            }
            _behaviour.enabled = authority;
        }
        // Physics and the physics-driven animator transitions belong to the authority only.
        if (_jumper.Controller != null) _jumper.Controller.enabled = authority && !IsDead;
        if (_jumper.AnimatorInjector != null) _jumper.AnimatorInjector.enabled = authority;
        if (_jumper.Inputs != null && !authority)
        {
            _jumper.Inputs.HorizontalInput = 0f;
            _jumper.Inputs.Jump = false;
        }
        if (!authority)
        {
            _appliedPhase = PhaseIdle;
            _jumper.Status.IsGrounded = true;
            if (Core.Logic.Penitent != null) _jumper.Target = Core.Logic.Penitent.gameObject;
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_jumper != null && target != null) _jumper.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_jumper == null || IsDead) return;
        _jumper.entityCurrentState = (EntityStates)state;
        _jumper.SetOrientation((EntityOrientation)orientation);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _jumper == null || IsDead || state >= PhaseStates.Length) return;

        // Airborne phases make the follower's attack area live for its local Penitent.
        _jumper.Status.IsGrounded = state != PhaseAscending && state != PhaseMax && state != PhaseDescending;
        if (state == _appliedPhase) return;
        _appliedPhase = state;
        if (EnemyDiagnostics.EnableJumperDiagnostics)
        {
            CurrentAnimatorPhase(out string before);
            SharedDiagnosticLogger.Info($"[JumperDiag] FOLLOW recv phase={PhaseStates[state]} animBefore={before} pos={_jumper.transform.position} t={Time.realtimeSinceStartup:0.000}");
            _diagTrailUntil = Time.realtimeSinceStartup + 1.5f;
        }

        Animator animator = _jumper.Animator;
        if (animator == null) return;
        int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (current == PhaseHashes[state] || current == DeathStateHash) return;
        // JumpReady/JumpMax advance by exit time on their own; Landing returns to Idle by itself.
        if (state == PhaseIdle && current == PhaseHashes[PhaseLanding]) return;
        animator.Play(PhaseStates[state]);
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_jumper == null || IsDead || _jumper.Flash == null) return;
        _jumper.Flash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_jumper == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_jumper.Flash != null) _jumper.Flash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla JumperBehaviour.OnDeathJumper (OnDeath): weapon collider, controller and contact
        // damage off, DEATH trigger. It only runs if this copy's behaviour started, and a second
        // DEATH trigger would restart the clip, so the trigger is guarded.
        if (_jumper == null) return;
        if (_jumper.Attack != null && _jumper.Attack.AttackArea != null && _jumper.Attack.AttackArea.WeaponCollider != null)
            _jumper.Attack.AttackArea.WeaponCollider.enabled = false;
        if (_jumper.Controller != null) _jumper.Controller.enabled = false;
        _jumper.DamageByContact = false;

        // JumperAnimator.Death needs the injector to have started; set the trigger directly.
        Animator animator = _jumper.Animator;
        if (animator == null) return;
        if (animator.GetCurrentAnimatorStateInfo(0).shortNameHash == DeathStateHash || animator.GetBool("DEATH")) return;
        animator.SetTrigger("DEATH");
    }
}
