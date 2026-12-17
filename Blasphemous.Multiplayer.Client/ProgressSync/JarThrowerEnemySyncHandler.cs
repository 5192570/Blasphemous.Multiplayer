using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.JarThrower.Animator;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using JarThrowerEnemy = Gameplay.GameControllers.Enemies.JarThrower.JarThrower;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the jar thrower (<see cref="JarThrowerEnemy"/>, EN32).
///
/// Vanilla: a StateMachine (Wander → Chase → Attack) drives JarThrowerBehaviour. Wander walks and
/// drinks to heal below half life; Chase hops toward a seen target (BossJumpAttack curve); Attack
/// runs, then jumps in place and throws a jar at the apex (JarThrowerAnimator.ThrowJar, a clip event).
/// The jar only hurts a collider tagged Penitent. The animator is partly physics-driven
/// (JarThrowerAnimator.OnUpdate sets GROUNDED and REACH_MAX_HEIGHT).
///
/// Online, the authority runs all of that against EnemySync's committed target (vision sees puppets,
/// VisionConeRemotePlayerPatch). Followers turn off the state machine, the controller and the
/// animator's OnUpdate, take position from snapshots and play the authority's animator state from
/// SpecialState (the bools are set to match so the controller does not leave it on its own). The
/// jump curve is blocked on followers. Each throw is relayed (EnemyAttack): the follower throws its
/// own jar at the nearest player on the side it faces, which can only hurt its local Penitent; the
/// clip event's throw is blocked there so it is not thrown twice. Healing changes life on the
/// authority and reaches followers through the health snapshots. Hits only flash. Death: DEATH and
/// the Death clip, whose event deactivates the object.
/// </summary>
public sealed class JarThrowerEnemySyncHandler : EnemySyncHandler
{
    private static readonly string[] PhaseStates =
    {
        "Idle", "Walk", "Run", "Drink", "JumpStart", "AscendingLoop", "MaxHeight", "DescendingLoop", "Landing",
        "MaxHeightAttack", "AttackDescendingLoop", "AttackLanding",
    };
    private const byte PhaseIdle = 0;
    private const byte PhaseWalk = 1;
    private const byte PhaseRun = 2;
    private const byte PhaseJumpStart = 4;
    private const byte PhaseAscending = 5;
    private const byte PhaseMaxHeight = 6;
    private const byte PhaseDescending = 7;
    private const byte PhaseMaxHeightAttack = 9;
    private const byte PhaseAttackDescending = 10;
    private const byte PhaseAttackLanding = 11;
    private static readonly int[] PhaseHashes = BuildHashes();
    private static readonly int DeathStateHash = Animator.StringToHash("Death");

    private JarThrowerEnemy _thrower;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;
    private byte _appliedPhase = byte.MaxValue;

    private static int[] BuildHashes()
    {
        int[] hashes = new int[PhaseStates.Length];
        for (int i = 0; i < hashes.Length; i++) hashes[i] = Animator.StringToHash(PhaseStates[i]);
        return hashes;
    }

    protected override void OnAttach() => _thrower = Enemy as JarThrowerEnemy;

    internal override bool IsWalking => false;
    // No hurt animation, only a flash, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _thrower == null || _thrower.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _thrower == null ? null : _thrower.Animator;
            if (animator == null) return PhaseIdle;
            int hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            for (byte phase = 0; phase < PhaseHashes.Length; phase++)
                if (PhaseHashes[phase] == hash) return phase;
            return PhaseIdle;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_thrower == null) return;
        _isAuthority = authority;
        bool alive = !IsDead;
        if (_thrower.StateMachine != null) _thrower.StateMachine.enabled = authority && alive;
        if (_thrower.Controller != null) _thrower.Controller.enabled = authority && alive;
        if (_thrower.AnimatorInjector != null) _thrower.AnimatorInjector.enabled = authority;
        if (authority) return;

        _appliedPhase = byte.MaxValue;
        if (_thrower.Inputs != null)
        {
            _thrower.Inputs.HorizontalInput = 0f;
            _thrower.Inputs.Jump = false;
        }
        _thrower.IsAttacking = false;
        if (Core.Logic.Penitent != null) _thrower.Target = Core.Logic.Penitent.gameObject;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_thrower != null && target != null) _thrower.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_thrower == null || IsDead) return;
        _thrower.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_thrower.Status.Orientation != facing) _thrower.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _thrower == null || IsDead || state >= PhaseStates.Length) return;
        bool airborne = state >= PhaseJumpStart && state != 8 && state != PhaseAttackLanding;
        _thrower.Status.IsGrounded = !airborne;
        if (state == _appliedPhase) return;
        _appliedPhase = state;

        Animator animator = _thrower.Animator;
        if (animator == null) return;
        // The bools the authority's animator holds in this state, so no transition leaves it here.
        bool attacking = state >= PhaseMaxHeightAttack;
        animator.SetBool("GROUNDED", !airborne);
        animator.SetBool("ATTACKING", attacking);
        animator.SetBool("REACH_MAX_HEIGHT", state == PhaseMaxHeight || state == PhaseDescending ||
            state == PhaseMaxHeightAttack || state == PhaseAttackDescending);
        animator.SetBool("WALK", state == PhaseWalk);
        animator.SetBool("RUN", state == PhaseRun);
        animator.ResetTrigger("JUMP");
        animator.ResetTrigger("DRINK");

        int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (current == PhaseHashes[state] || current == DeathStateHash) return;
        animator.Play(PhaseStates[state]);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_thrower == null || IsDead || _thrower.AnimatorInjector == null || _thrower.JarAttack == null) return false;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_thrower.Status.Orientation != facing) _thrower.SetOrientation(facing);
        GameObject aim = EnemyPlayerTargets.NearestPreferringFacing(_thrower.transform.position, facing);
        if (aim == null) return false;
        _thrower.Target = aim;
        _replayingRemoteAttack = true;
        try
        {
            _thrower.AnimatorInjector.ThrowJar();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_thrower == null || IsDead || _thrower.ColorFlash == null) return;
        _thrower.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        // A lethal hit runs vanilla OnDeath on this copy (state machine off, Death coroutine).
        if (_thrower == null || dead) return;
        if (_thrower.ColorFlash != null) _thrower.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla Death() loops on the behaviour being enabled, which a follower's may not be: DEATH
        // and the Death clip directly. The clip's event deactivates the object.
        if (_thrower == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_thrower.StateMachine != null) _thrower.StateMachine.enabled = false;
        if (_thrower.Controller != null) _thrower.Controller.enabled = false;
        if (_thrower.DamageArea != null && _thrower.DamageArea.DamageAreaCollider != null)
            _thrower.DamageArea.DamageAreaCollider.enabled = false;
        Animator animator = _thrower.Animator;
        if (animator == null) return;
        animator.SetBool("DEATH", true);
        if (animator.GetCurrentAnimatorStateInfo(0).shortNameHash != DeathStateHash) animator.Play("Death");
    }

    internal static JarThrowerEnemySyncHandler Find(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        JarThrowerEnemy thrower = component.GetComponentInParent<JarThrowerEnemy>();
        return thrower == null ? null : thrower.GetComponent<JarThrowerEnemySyncHandler>();
    }
}

/// <summary>
/// Authority: relays each jar to followers. Follower: the clip event's throw is dropped (the relayed
/// one throws it), unless it is that relayed throw.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(JarThrowerAnimator), nameof(JarThrowerAnimator.ThrowJar))]
internal static class JarThrowerThrowSyncPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(JarThrowerAnimator __instance)
    {
        JarThrowerEnemySyncHandler handler = JarThrowerEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy || handler.IsReplayingRemoteAttack;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(JarThrowerAnimator __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

/// <summary>Followers take position from snapshots: the jump curve (a clip event) would fight them.</summary>
[HarmonyLib.HarmonyPatch(typeof(JarThrowerAnimator), nameof(JarThrowerAnimator.UseJumpCurve))]
internal static class JarThrowerJumpCurvePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(JarThrowerAnimator __instance)
    {
        JarThrowerEnemySyncHandler handler = JarThrowerEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}
