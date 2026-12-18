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
/// by vanilla (Damage restarts it after a parry; EnablePhysics on landing).
///
/// Parry: on the shared two-way parry core (<see cref="EnemyParrySync"/>; this class is its
/// <see cref="IEnemyParryPresentation"/>), shaped like the old flagellant's. Vanilla Acolyte.Parry:
/// GotParry on, movement lerp stopped; AcolyteBehaviour.Parry: ParryReaction at animator speed
/// 1.75, StopBehaviour, and a short lunge toward the local Penitent. ParryReaction is left by HURT
/// (Damage: GotParry off, StartBehaviour) or by its ParryBehaviour (1 s) → Alive (Idle, speed 1,
/// life to half base, StartBehaviour). Alive leaves GotParry on, so <see cref="AcolyteAlivePatch"/>
/// clears it online and keeps a follower's health. The host's mirror of a guest's parry holds the
/// tree until every parrier recovers. A parry on the authority's copy reaches followers as
/// SpecialState 1 (ParryReaction held).
/// </summary>
public sealed class AcolyteEnemySyncHandler : EnemySyncHandler, IEnemyParryPresentation
{
    private const float AttackReplayLocomotionHold = 0.3f;
    // After this player's own stagger ends, the host still shows it parried until the report lands.
    private const float OwnParryEchoHold = 0.5f;
    private const float ParryAnimatorSpeed = 1.75f;
    private const byte PresentationNormal = 0;
    private const byte PresentationParried = 1;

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
    private bool _isAuthority;
    private bool _mirroredParry;
    private bool _mirrorStoppedTree;
    private float _ownParryEndedAt = -10f;
    private EnemyParrySync _parry;

    protected override void OnAttach()
    {
        _acolyte = Enemy as Acolyte;
        _behaviour = _acolyte == null ? null : _acolyte.GetComponent<AcolyteBehaviour>();
        if (_acolyte != null) _parry ??= new EnemyParrySync(_acolyte, this);
    }

    internal override EnemyParrySync ParrySync => _parry;
    internal override bool PrefersReachableTargets => true;

    internal override byte SpecialState => _behaviour != null && _behaviour.GotParry ? PresentationParried : PresentationNormal;

    internal override bool IsWalking => _acolyte != null && _acolyte.Inputs != null && Mathf.Abs(_acolyte.Inputs.HorizontalInput) > 0.01f;
    // The hurt reaction is an animator trigger, not an entity state, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;
    internal override bool BlockFollowerBehaviourStart => true;

    private bool IsDead => _acolyte == null || _acolyte.Status.Dead;

    internal override void OnSyncUpdate()
    {
        _parry?.Tick();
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
        _parry.SetAuthority(authority);
        _isAuthority = authority;
        _mirrorStoppedTree = false;
        _mirroredParry = false;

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
        // This player's own stagger runs its vanilla course; the authority's state applies after it.
        if (_parry.OwnsLocalParry) return;
        _acolyte.SetOrientation((EntityOrientation)orientation);
        if (_acolyte.AnimatorInyector == null || Time.time < _holdLocomotionUntil || _mirroredParry) return;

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

    // Leave a ParryReaction this player does not own (a stale or replayed one).
    private void ClearParryReaction()
    {
        if (_parry.OwnsLocalParry) return;
        Animator animator = _acolyte.Animator;
        if (animator == null || animator.GetCurrentAnimatorStateInfo(0).shortNameHash != ParryReactionStateHash) return;
        if (_behaviour != null) _behaviour.GotParry = false;
        animator.speed = 1f;
        animator.Play("Idle");
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_acolyte == null || _isAuthority || IsDead || _acolyte.AnimatorInyector == null) return;
        Animator animator = _acolyte.Animator;
        if (animator == null) return;
        bool inParry = animator.GetCurrentAnimatorStateInfo(0).shortNameHash == ParryReactionStateHash;
        bool ownsParry = _parry.OwnsLocalParry;
        if (state == PresentationParried)
        {
            // Just after the own stagger ended, the authority still mirrors it until the report lands.
            bool echo = Time.time - _ownParryEndedAt < OwnParryEchoHold;
            if (!inParry && !ownsParry && !echo)
            {
                if (_behaviour != null) _behaviour.GotParry = true;
                _acolyte.AnimatorInyector.ParryReaction();
                animator.speed = ParryAnimatorSpeed;
            }
            _mirroredParry = true;
            return;
        }
        if (!_mirroredParry) return;
        _mirroredParry = false;
        if (inParry && !ownsParry) ClearParryReaction();
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_acolyte == null || _acolyte.AnimatorInyector == null || IsDead) return false;

        // The authority attacked before this player's parry reached it; the mirror will cut it short.
        if (_parry.OwnsLocalParry) return true;
        _mirroredParry = false;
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
        _parry.OnRemoteHit();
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
        // A riposte on a staggered copy ends the stagger (and a mirror) as vanilla Damage does.
        _parry.OnAuthoritativeHit();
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
        _parry.OnDeath();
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

    // ---- Parry presentation (EnemyParrySync) ---------------------------------------------------

    bool IEnemyParryPresentation.IsParried => _behaviour != null && _behaviour.GotParry;

    // Vanilla Acolyte.Parry / AcolyteBehaviour.Parry without the camera shake and the lunge toward
    // the host's own Penitent: GotParry, ParryReaction at 1.75, tree held until every parrier recovers.
    void IEnemyParryPresentation.BeginParryMirror()
    {
        if (_behaviour == null || _acolyte.AnimatorInyector == null) return;
        _acolyte.IsAttacking = false;
        _behaviour.GotParry = true;
        _acolyte.StopMovementLerping();
        _behaviour.StopMovement();
        _behaviour.StopBehaviour();
        _mirrorStoppedTree = true;
        _acolyte.AnimatorInyector.ParryReaction();
        if (_acolyte.Animator != null) _acolyte.Animator.speed = ParryAnimatorSpeed;
    }

    // Restore: vanilla Alive's recovery (Idle, speed 1) without its life rewrite. Either way the held
    // tree restarts, unless the acolyte died.
    void IEnemyParryPresentation.EndParryMirror(bool restore)
    {
        if (_behaviour == null) return;
        if (restore && !IsDead)
        {
            _behaviour.GotParry = false;
            if (_acolyte.AnimatorInyector != null) _acolyte.AnimatorInyector.Idle();
            Animator animator = _acolyte.Animator;
            if (animator != null)
            {
                animator.speed = 1f;
                animator.Play("Idle");
            }
        }
        if (!_mirrorStoppedTree) return;
        _mirrorStoppedTree = false;
        if (!IsDead && _isAuthority) _behaviour.StartBehaviour();
    }

    // Vanilla Acolyte.Damage on a parried copy clears GotParry (and restarts the tree, which the
    // mirror's end or the follower guard handles); the hurt clip comes from the caller.
    bool IEnemyParryPresentation.ApplyParriedHit()
    {
        if (_behaviour != null) _behaviour.GotParry = false;
        return true;
    }

    // Own riposte or recovery: vanilla already moved the copy on. The authority's hit: its hurt cue
    // leaves ParryReaction and the next snapshot applies the authority's state.
    void IEnemyParryPresentation.OnOwnedParryEnded(bool byAuthority)
    {
        _ownParryEndedAt = byAuthority ? -10f : Time.time;
    }

    internal bool IsAuthorityCopy => _isAuthority;

    // dbg enemies: target, facing, sight and sensors, to see why it stands still.
    internal override string DescribeAiForDebug()
    {
        if (_acolyte == null) return "no acolyte";
        var text = new System.Text.StringBuilder();
        NodeCanvas.BehaviourTrees.BehaviourTreeOwner owner = _acolyte.GetComponent<NodeCanvas.BehaviourTrees.BehaviourTreeOwner>();
        text.Append("tree=").Append(owner == null ? "none" : owner.isRunning ? (owner.isPaused ? "paused" : "running") : "stopped");
        GameObject target = _acolyte.Target;
        text.Append(", target=").Append(target == null ? "null" : target.name);
        GameObject behaviourTarget = _behaviour == null ? null : _behaviour.Target;
        text.Append(", treeTarget=").Append(behaviourTarget == null ? "null" : behaviourTarget.name);
        text.Append(", facing=").Append(_acolyte.Status.Orientation);
        text.Append(", attacking=").Append(_acolyte.IsAttacking);
        if (_behaviour != null)
        {
            text.Append(", onSight=").Append(_behaviour.IsTargetOnSight).Append(" onRange=").Append(_behaviour.IsTargetOnRange)
                .Append(" floorAhead=").Append(_behaviour.SensorHitsFloor).Append(" gotParry=").Append(_behaviour.GotParry);
        }
        if (_acolyte.Animator != null)
        {
            AnimatorStateInfo info = _acolyte.Animator.GetCurrentAnimatorStateInfo(0);
            text.Append(", stateHash=").Append(info.shortNameHash).Append('@').Append(info.normalizedTime.ToString("0.00"));
        }
        text.Append(", sensors: vision=").Append(FlagellantEnemySyncHandler.DescribeSensor(_visualSensor))
            .Append(" hearing=").Append(FlagellantEnemySyncHandler.DescribeSensor(_hearingSensor));
        return text.ToString();
    }

    internal static AcolyteEnemySyncHandler FindHandler(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<AcolyteEnemySyncHandler>();
    }
}

/// <summary>
/// Online: vanilla Alive (the parry recovery) leaves GotParry on, which the parry core reads as the
/// stagger; clear it. A follower's recovery must not rewrite the authority's health (Alive sets life
/// to half the base).
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(AcolyteBehaviour), nameof(AcolyteBehaviour.Alive))]
internal static class AcolyteAlivePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(AcolyteBehaviour __instance, out float __state)
    {
        __state = -1f;
        AcolyteEnemySyncHandler handler = AcolyteEnemySyncHandler.FindHandler(__instance);
        if (handler != null && !handler.IsAuthorityCopy && handler.Enemy != null) __state = handler.Enemy.CurrentLife;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(AcolyteBehaviour __instance, float __state)
    {
        AcolyteEnemySyncHandler handler = AcolyteEnemySyncHandler.FindHandler(__instance);
        if (handler == null) return;
        __instance.GotParry = false;
        if (__state >= 0f && handler.Enemy != null) handler.Enemy.CurrentLife = __state;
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
