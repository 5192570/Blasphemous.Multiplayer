using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Acolyte.Attack;
using Gameplay.GameControllers.Enemies.Acolyte;
using Gameplay.GameControllers.Enemies.Acolyte.IA;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Acolyte class (spawn targets acolyte and acolyteb share it).
///
/// Phase 1 host-puppet sync, Fool-shaped: the scene authority runs the vanilla tree; followers keep
/// it stopped and are posed from snapshots (walk/idle, facing), replay each attack from the
/// EnemyAttack packet (the attack clip's window hits the follower's local Penitent), play the
/// hurt trigger and flash on hits, and play the vanilla death.
///
/// Remote players (authority side): the tree (AcolyteBehaviourTree) senses players with NodeCanvas
/// CheckTrigger2D (TriggerStay, tag Penitent) on the visual and hearing sensors and saves the
/// touching object into penitentTransform, which is bound to AcolyteBehaviour.Target. The sensors
/// are registered with <see cref="RemoteTriggerSensorBridge"/> so a puppet inside them counts too.
/// CanSeeTarget (VisionCone on Enemy.Target) accepts a puppet via
/// <see cref="VisionConeRemotePlayerPatch"/>, and <see cref="AcolyteCanSeeTreeTargetPatch"/> tests the
/// tree's own target when it differs from the committed one, so sight follows whoever is chased.
///
/// Online, execution is disabled (the killing hit kills) and a follower's tree cannot be restarted
/// by vanilla (Damage restarts it after a parry; EnablePhysics on landing). A local parry on a
/// follower stays presentation only: the next attack replay or movement clears ParryReaction.
/// </summary>
public sealed class AcolyteEnemySyncHandler : EnemySyncHandler
{
    private const float AttackReplayLocomotionHold = 0.3f;

    private static readonly int AttackStateHash = Animator.StringToHash("Attack");
    private static readonly int DeathStateHash = Animator.StringToHash("Death");
    private static readonly int ParryReactionStateHash = Animator.StringToHash("ParryReaction");

    private Acolyte _acolyte;
    private AcolyteBehaviour _behaviour;
    private Collider2D _visualSensor;
    private Collider2D _hearingSensor;
    private bool _registeredSensors;
    private bool _wasFollower;
    private bool _replayingRemoteAttack;
    private float _holdLocomotionUntil;

    protected override void OnAttach()
    {
        _acolyte = Enemy as Acolyte;
        _behaviour = _acolyte == null ? null : _acolyte.GetComponent<AcolyteBehaviour>();
    }

    internal override bool IsWalking => _acolyte != null && _acolyte.Inputs != null && Mathf.Abs(_acolyte.Inputs.HorizontalInput) > 0.01f;
    // The hurt reaction is an animator trigger, not an entity state, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;
    internal override bool BlockFollowerBehaviourStart => true;

    private bool IsDead => _acolyte == null || _acolyte.Status.Dead;

    internal override void OnSyncUpdate()
    {
        if (!_registeredSensors && _behaviour != null) RegisterSensors();
    }

    private void RegisterSensors()
    {
        // Sensors resolve once; the bridge only answers while this copy is the authority.
        _registeredSensors = true;
        EnemySync sync = GetComponent<EnemySync>();
        if (sync == null) { _registeredSensors = false; return; }
        try { _visualSensor = _behaviour.GetVisualSensor(); } catch (System.Exception) { _visualSensor = null; }
        try { _hearingSensor = _behaviour.GetHearingSensor(); } catch (System.Exception) { _hearingSensor = null; }
        RemoteTriggerSensorBridge.Register(_visualSensor, sync);
        RemoteTriggerSensorBridge.Register(_hearingSensor, sync);
    }

    private void OnDestroy()
    {
        RemoteTriggerSensorBridge.Unregister(_visualSensor);
        RemoteTriggerSensorBridge.Unregister(_hearingSensor);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_acolyte == null || _behaviour == null) return;

        _behaviour.EnableBehaviourOnLoad = authority;
        if (!authority)
        {
            _wasFollower = true;
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _acolyte.Target = Core.Logic.Penitent.gameObject;
        }
        _behaviour.enabled = authority;

        // A copy that was a follower had its tree stopped; vanilla only starts it on load/landing.
        if (authority && _wasFollower && !IsDead)
        {
            _wasFollower = false;
            _behaviour.StartBehaviour();
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_acolyte != null && target != null) _acolyte.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_acolyte == null || IsDead) return;
        _acolyte.entityCurrentState = (EntityStates)state;
        _acolyte.SetOrientation((EntityOrientation)orientation);
        if (_acolyte.AnimatorInyector == null || Time.time < _holdLocomotionUntil) return;

        if (walking)
        {
            ClearParryReaction();
            _acolyte.AnimatorInyector.Wander();
        }
        else
        {
            _acolyte.AnimatorInyector.Idle();
        }
    }

    // A local parry plays ParryReaction, which has no exit of its own (vanilla leaves it on the
    // riposte's hurt or a tree restart). The authority never saw the parry, so leave it when the
    // authority acts again.
    private void ClearParryReaction()
    {
        Animator animator = _acolyte.Animator;
        if (animator == null || animator.GetCurrentAnimatorStateInfo(0).shortNameHash != ParryReactionStateHash) return;
        animator.speed = 1f;
        animator.Play("Idle");
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_acolyte == null || _acolyte.AnimatorInyector == null || IsDead) return false;

        _acolyte.SetOrientation((EntityOrientation)orientation);
        ClearParryReaction();
        // A snapshot in the same frame would reset ATTACK before the animator leaves Idle/Walk.
        _holdLocomotionUntil = Time.time + AttackReplayLocomotionHold;
        _replayingRemoteAttack = true;
        try
        {
            _acolyte.AnimatorInyector.Attack(true);
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_acolyte == null || IsDead) return;
        PlayHurt();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_acolyte == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        PlayHurt();
        if (_behaviour != null) _behaviour.Damage();
    }

    // Vanilla Acolyte.Damage: no hurt reaction while the Attack state plays.
    private void PlayHurt()
    {
        if (_acolyte.AttackAnimations != null && _acolyte.AttackAnimations.ColorFlash != null)
            _acolyte.AttackAnimations.ColorFlash.TriggerColorFlash();
        Animator animator = _acolyte.Animator;
        if (animator != null && animator.GetCurrentAnimatorStateInfo(0).shortNameHash == AttackStateHash) return;
        if (_acolyte.AnimatorInyector != null) _acolyte.AnimatorInyector.Damage();
    }

    internal override void ApplyDeath()
    {
        // Vanilla AcolyteOnEntityDie (OnDeath): stop tree and movement, DEATH trigger. It already ran
        // if this copy's behaviour started; a second DEATH trigger would restart the clip.
        if (_acolyte == null) return;
        _acolyte.DisableDamageArea();
        if (_behaviour != null)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
        }
        _acolyte.StopMovementLerping();

        Animator animator = _acolyte.Animator;
        if (animator == null || _acolyte.AnimatorInyector == null) return;
        if (animator.GetCurrentAnimatorStateInfo(0).shortNameHash == DeathStateHash || animator.GetBool("DEATH")) return;
        _acolyte.AnimatorInyector.Dead();
    }
}

/// <summary>Authority: forwards each native attack (Attack state entered) to followers.</summary>
[HarmonyLib.HarmonyPatch(typeof(AcolyteAttackBehaviour), nameof(AcolyteAttackBehaviour.OnStateEnter))]
internal static class AcolyteAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(Animator animator)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return;
        Acolyte acolyte = animator.GetComponentInParent<Acolyte>();
        if (acolyte == null) return;
        AcolyteEnemySyncHandler handler = acolyte.GetComponent<AcolyteEnemySyncHandler>();
        if (handler == null || handler.IsReplayingRemoteAttack) return;
        EnemySync sync = acolyte.GetComponent<EnemySync>();
        if (sync == null || !sync.IsAuthority) return;
        sync.NotifyNativeAttackStarted();
    }
}

/// <summary>
/// Online: CanSeeTarget tests Enemy.Target (the committed player), while the tree chases its own
/// penitentTransform (AcolyteBehaviour.Target, possibly another player inside a sensor). When the
/// two differ, also accept sight of the tree's target.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(AcolyteBehaviour), nameof(AcolyteBehaviour.CanSeeTarget), HarmonyLib.MethodType.Getter)]
internal static class AcolyteCanSeeTreeTargetPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(AcolyteBehaviour __instance, Acolyte ____acolyte, ref bool __result)
    {
        if (__result || __instance == null || ____acolyte == null || ____acolyte.VisionCone == null || !EnemySyncManager.IsConnected) return;
        GameObject treeTarget = __instance.Target;
        if (treeTarget == null || treeTarget == ____acolyte.Target) return;
        __result = ____acolyte.VisionCone.CanSeeTarget(treeTarget.transform, "Penitent");
    }
}
