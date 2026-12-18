using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Entities;
using System.Collections.Generic;
using UnityEngine;
using FlagellantAttackAnimations = Gameplay.GameControllers.Enemies.Flagellant.Animator.FlagellantAttackAnimations;
using FlagellantAttackBehaviour = Gameplay.GameControllers.AnimationBehaviours.Enemies.Flagellant.FlagellantAttackBehaviour;
using FlagellantBehaviour = Gameplay.GameControllers.Enemies.Flagellant.IA.FlagellantBehaviour;
using FlagellantEnemy = Gameplay.GameControllers.Enemies.Flagellant.Flagellant;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the older Flagellant class (prefab FlagellantVariant_B / EV01, spawn target
/// flagellantb). Not to be confused with <see cref="NewFlagellantEnemySyncHandler"/> (EN01).
///
/// Acolyte-shaped: the authority runs the vanilla tree (FlagellantVariant_B_BehaviourTree). It senses
/// players with NodeCanvas CheckTrigger2D (TriggerStay, tag Penitent) on the visual and hearing
/// sensors and saves the touching object into penitentTransform; the sensors are registered with
/// <see cref="RemoteTriggerSensorBridge"/> so a puppet inside them counts too. The tree then gates the
/// chase with CheckLOS2D (layer mask 256, level geometry). Its fields (agentCollider, hits and a
/// cached collider lambda) match the NodeCanvas form that fails only on a collider other than the
/// agent's or the target's, so a collider-less puppet passes when no wall is in between, like the
/// local Penitent. That is the open question this handler's first test answers.
///
/// Followers keep the tree stopped and the behaviour disabled. Animator bools come from snapshots:
/// WALK is the walking flag; SpecialState carries 1 chasing (CHASING), 2 airborne (GROUNDED false,
/// so the falling clips play), 3 parried (ParryReaction). Followers set GROUNDED themselves, since
/// only the stopped behaviour updates it. Attacks replay from the EnemyAttack packet (ATTACK bool;
/// the clip's events hit the follower's local Penitent). A follower skips its own attack step
/// (MoveFlagellant), the attack clip's turn toward its local Penitent, the heavy-hit knock-back and
/// the turn toward a local attacker: position and facing come from snapshots.
///
/// Hits play HURT (vanilla DamageImpact, any state). Death: vanilla goes Hurt → Overthrow → Death,
/// each state forwarding straight on once the flagellant is dead, and the Death clip destroys the
/// object; a remote death plays Death directly after clearing pending triggers (the Reek lesson).
/// Parry: on the shared two-way parry core (<see cref="EnemyParrySync"/>; this class is its
/// <see cref="IEnemyParryPresentation"/>). Vanilla: GotParry on and the ParryReaction clip; the AI
/// tree keeps running; ParryReaction is left only by HURT/OVERTHROW (Any State) or by its
/// ParryBehaviour (1 s) → Behaviour.Alive (Idle, life to half base, StartBehaviour). Alive leaves
/// GotParry on (only Damage clears it), so <see cref="FlagellantAlivePatch"/> clears it online: the
/// core reads GotParry as the stagger. The host's mirror of a guest's parry stops the tree (the
/// stagger can outlast vanilla's 1 s) and restarts it when the mirror ends. Execution disabled online.
/// </summary>
public sealed class FlagellantEnemySyncHandler : EnemySyncHandler, IEnemyParryPresentation
{
    private const float AttackReplayLocomotionHold = 0.3f;
    // After this player's own stagger ends, the host still shows it parried until the report lands.
    private const float OwnParryEchoHold = 0.5f;
    private const byte PresentationNormal = 0;
    private const byte PresentationChasing = 1;
    private const byte PresentationAirborne = 2;
    private const byte PresentationParried = 3;

    private static readonly int WalkHash = Animator.StringToHash("WALK");
    private static readonly int ChasingHash = Animator.StringToHash("CHASING");
    private static readonly int AttackHash = Animator.StringToHash("ATTACK");
    private static readonly int GroundedHash = Animator.StringToHash("GROUNDED");
    private static readonly int HurtTriggerHash = Animator.StringToHash("HURT");
    private static readonly int OverthrowTriggerHash = Animator.StringToHash("OVERTHROW");
    private static readonly int ParryReactionStateHash = Animator.StringToHash("ParryReaction");
    private static readonly int DeathStateHash = Animator.StringToHash("Death");
    private static readonly int OverthrowStateHash = Animator.StringToHash("Overthrow");

    // Followers only; looked up from animator state behaviours without a per-frame component search.
    private static readonly Dictionary<Animator, FlagellantEnemySyncHandler> FollowersByAnimator =
        new Dictionary<Animator, FlagellantEnemySyncHandler>();
    // Every copy, for the authority's per-frame swing check during attacks.
    private static readonly Dictionary<Animator, FlagellantEnemySyncHandler> HandlersByAnimator =
        new Dictionary<Animator, FlagellantEnemySyncHandler>();

    private FlagellantEnemy _flagellant;
    private FlagellantBehaviour _behaviour;
    private Animator _animator;
    private Collider2D _visualSensor;
    private Collider2D _hearingSensor;
    private bool _registeredSensors;
    private bool _isAuthority = true;
    private bool _wasFollower;
    private bool _replayingRemoteAttack;
    private bool _mirroredParry;
    private bool _deathPlayed;
    private bool _lastWalking;
    private float _holdLocomotionUntil;
    private float _ownParryEndedAt = -10f;
    private bool _mirrorStoppedTree;
    private EnemyParrySync _parry;
    // Authority: swings started inside the current Attack state (its clip loops while ATTACK holds).
    private int _attackSwing;

    protected override void OnAttach()
    {
        _flagellant = Enemy as FlagellantEnemy;
        _behaviour = _flagellant == null ? null : _flagellant.GetComponent<FlagellantBehaviour>();
        _animator = _flagellant == null ? null : _flagellant.Animator;
        if (_flagellant != null) _parry ??= new EnemyParrySync(_flagellant, this);
        if (_animator != null) HandlersByAnimator[_animator] = this;
    }

    internal static FlagellantEnemySyncHandler FindByAnimator(Animator animator) =>
        animator != null && HandlersByAnimator.TryGetValue(animator, out FlagellantEnemySyncHandler handler) ? handler : null;

    internal void NoteAttackStateEntered() => _attackSwing = 0;

    /// <summary>Authority: true once per new loop of the Attack clip while ATTACK is still on.</summary>
    internal bool TakeNewSwing(Animator animator, AnimatorStateInfo stateInfo)
    {
        if (!_isAuthority || IsDead || _replayingRemoteAttack) return false;
        int swing = Mathf.FloorToInt(stateInfo.normalizedTime);
        if (swing <= _attackSwing) return false;
        _attackSwing = swing;
        // Leaving the state (ATTACK off, exit time reached) also passes a loop boundary.
        return animator.GetBool(AttackHash) && !animator.IsInTransition(0);
    }

    internal override EnemyParrySync ParrySync => _parry;

    internal static FlagellantEnemySyncHandler FindFollower(Animator animator)
    {
        if (animator == null || !FollowersByAnimator.TryGetValue(animator, out FlagellantEnemySyncHandler handler)) return null;
        return handler != null && !handler._isAuthority ? handler : null;
    }

    internal static bool IsFollowerCopy(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return false;
        FlagellantEnemySyncHandler handler = component.GetComponentInParent<FlagellantEnemySyncHandler>();
        return handler != null && !handler._isAuthority;
    }

    internal override bool IsWalking => _animator != null && _animator.GetBool(WalkHash);

    internal override byte SpecialState
    {
        get
        {
            if (_animator == null || IsDead) return PresentationNormal;
            if (!_animator.GetBool(GroundedHash)) return PresentationAirborne;
            if (_animator.GetCurrentAnimatorStateInfo(0).shortNameHash == ParryReactionStateHash) return PresentationParried;
            return _animator.GetBool(ChasingHash) ? PresentationChasing : PresentationNormal;
        }
    }

    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;
    internal override bool BlockFollowerBehaviourStart => true;

    private bool IsDead => _flagellant == null || _flagellant.Status.Dead;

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
        if (_animator != null)
        {
            FollowersByAnimator.Remove(_animator);
            HandlersByAnimator.Remove(_animator);
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_flagellant == null || _behaviour == null) return;
        _parry.SetAuthority(authority);
        _mirrorStoppedTree = false;
        _isAuthority = authority;
        if (_animator != null)
        {
            if (authority) FollowersByAnimator.Remove(_animator);
            else FollowersByAnimator[_animator] = this;
        }

        _behaviour.EnableBehaviourOnLoad = authority;
        if (!authority)
        {
            _wasFollower = true;
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _flagellant.Target = Core.Logic.Penitent.gameObject;
            // Only the stopped behaviour updates GROUNDED; a false default would send the attack and
            // run clips into the falling ones.
            if (_animator != null) _animator.SetBool(GroundedHash, true);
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
        if (_flagellant != null && target != null) _flagellant.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_flagellant == null || IsDead) return;
        _flagellant.entityCurrentState = (EntityStates)state;
        _flagellant.SetOrientation((EntityOrientation)orientation);
        _lastWalking = walking;
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_flagellant == null || _animator == null || IsDead || _isAuthority) return;

        bool airborne = state == PresentationAirborne;
        if (_animator.GetBool(GroundedHash) == airborne) _animator.SetBool(GroundedHash, !airborne);

        bool inParry = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash == ParryReactionStateHash;
        // This player's own stagger runs its vanilla course; the authority's state applies after it.
        bool ownsParry = _parry.OwnsLocalParry;
        if (state == PresentationParried)
        {
            // Just after the own stagger ended, the authority still mirrors it until the report lands.
            bool echo = Time.time - _ownParryEndedAt < OwnParryEchoHold;
            if (!inParry && !ownsParry && !echo && _flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.ParryReaction();
            _mirroredParry = true;
            return;
        }
        if (_mirroredParry)
        {
            _mirroredParry = false;
            if (inParry && !ownsParry) LeaveParryReaction();
        }

        if (Time.time < _holdLocomotionUntil || ownsParry) return;

        bool chasing = state == PresentationChasing;
        if ((chasing || _lastWalking) && inParry) LeaveParryReaction();
        SetBool(AttackHash, false);
        SetBool(WalkHash, _lastWalking && !chasing);
        SetBool(ChasingHash, chasing);
    }

    private void SetBool(int hash, bool value)
    {
        if (_animator.GetBool(hash) != value) _animator.SetBool(hash, value);
    }

    // A replayed ParryReaction (not this player's) is held: its ParryBehaviour is suppressed here.
    private void LeaveParryReaction()
    {
        if (_animator.GetCurrentAnimatorStateInfo(0).shortNameHash != ParryReactionStateHash) return;
        _animator.speed = 1f;
        _animator.Play("Idle");
        _flagellant.EnemyBehaviour.GotParry = false;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_flagellant == null || _flagellant.AnimatorInyector == null || IsDead) return false;

        // The authority attacked before this player's parry reached it; the mirror will cut it short.
        if (_parry.OwnsLocalParry) return true;
        _flagellant.SetOrientation((EntityOrientation)orientation);
        if (_animator != null) LeaveParryReaction();
        // A snapshot in the same frame would clear ATTACK before the animator leaves Idle/Walk.
        _holdLocomotionUntil = Time.time + AttackReplayLocomotionHold;
        _replayingRemoteAttack = true;
        try
        {
            _flagellant.AnimatorInyector.Attack(true);
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_flagellant == null || IsDead) return;
        _parry.OnRemoteHit();
        PlayHurt();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_flagellant == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        // A riposte on a staggered copy ends the stagger (and a mirror) as vanilla Damage does.
        _parry.OnAuthoritativeHit();
        PlayHurt();
        _flagellant.EnemyBehaviour.GotParry = false;
    }

    // Vanilla Flagellant.Damage: HURT (any state, can restart itself) when stun-lockable.
    private void PlayHurt()
    {
        if (_flagellant.canBeStunLocked && _flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.DamageImpact();
    }

    internal override void ApplyDeath()
    {
        // Vanilla FlagellantOnEntityDie: stop movement and the tree. The death clip is reached through
        // Hurt → Overthrow → Death on a local killing hit; a remote death plays it directly.
        if (_flagellant == null) return;
        _parry.OnDeath();
        _flagellant.DisableDamageArea();
        if (_behaviour != null)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
        }
        if (_deathPlayed || _animator == null) return;
        int current = _animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (current == DeathStateHash || current == OverthrowStateHash) { _deathPlayed = true; return; }
        _deathPlayed = true;
        // A pending HURT/OVERTHROW (e.g. the guest's held killing hit) must not pull it out of Death.
        _animator.ResetTrigger(HurtTriggerHash);
        _animator.ResetTrigger(OverthrowTriggerHash);
        _animator.speed = 1f;
        _animator.Play(DeathStateHash, 0, 0f);
    }

    // ---- Parry presentation (EnemyParrySync) ---------------------------------------------------

    bool IEnemyParryPresentation.IsParried => _flagellant != null && _flagellant.EnemyBehaviour != null && _flagellant.EnemyBehaviour.GotParry;

    // Vanilla FlagellantBehaviour.Parry without its call (GotParry, ParryReaction); the tree is held
    // too, since the stagger lasts until every parrier recovers.
    void IEnemyParryPresentation.BeginParryMirror()
    {
        if (_behaviour == null || _flagellant.AnimatorInyector == null) return;
        _flagellant.IsAttacking = false;
        _behaviour.GotParry = true;
        _behaviour.StopMovement();
        _behaviour.StopBehaviour();
        _mirrorStoppedTree = true;
        _flagellant.AnimatorInyector.ParryReaction();
    }

    // Restore: vanilla Alive's recovery (Idle) without its life rewrite. Either way the held tree
    // restarts, unless the flagellant died.
    void IEnemyParryPresentation.EndParryMirror(bool restore)
    {
        if (_behaviour == null) return;
        if (restore && !IsDead)
        {
            _behaviour.GotParry = false;
            if (_flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.Idle();
            if (_animator != null) _animator.Play("Idle");
        }
        if (!_mirrorStoppedTree) return;
        _mirrorStoppedTree = false;
        if (!IsDead && _isAuthority) _behaviour.StartBehaviour();
    }

    // Vanilla Flagellant.Damage on a parried copy clears GotParry; the hurt clip comes from the caller.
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

    // dbg enemies: what the tree and the animator are doing, to find why it stands still.
    internal override string DescribeAiForDebug()
    {
        if (_flagellant == null) return "no flagellant";
        var text = new System.Text.StringBuilder();
        NodeCanvas.BehaviourTrees.BehaviourTreeOwner owner = _flagellant.GetComponent<NodeCanvas.BehaviourTrees.BehaviourTreeOwner>();
        text.Append("tree=").Append(owner == null ? "none" : owner.isRunning ? (owner.isPaused ? "paused" : "running") : "stopped");
        text.Append(", saved=");
        try
        {
            NodeCanvas.Framework.Variable saved = owner == null || owner.blackboard == null ? null : owner.blackboard.GetVariable("penitentTransform");
            object value = saved == null ? null : saved.value;
            text.Append(value is Component c && c != null ? c.gameObject.name : value == null ? "null" : "destroyed");
        }
        catch (System.Exception e) { text.Append("error:").Append(e.GetType().Name); }
        GameObject target = _flagellant.Target;
        text.Append(", target=").Append(target == null ? "null" : target.name);
        text.Append(", distToTarget=").Append(_flagellant.DistanceToTarget.ToString("0.00"));
        text.Append(", facing=").Append(_flagellant.Status.Orientation);
        text.Append(", attacking=").Append(_flagellant.IsAttacking);
        text.Append(", gotParry=").Append(_behaviour != null && _behaviour.GotParry);
        try { text.Append(", canSee=").Append(_behaviour != null && target != null && _behaviour.CanSeeTarget); }
        catch (System.Exception e) { text.Append(", canSee=error:").Append(e.GetType().Name); }
        if (_animator != null)
        {
            AnimatorStateInfo info = _animator.GetCurrentAnimatorStateInfo(0);
            text.Append(", state=").Append(DescribeState(info.shortNameHash)).Append('@').Append(info.normalizedTime.ToString("0.00"));
            text.Append(", WALK=").Append(_animator.GetBool(WalkHash)).Append(" CHASING=").Append(_animator.GetBool(ChasingHash))
                .Append(" ATTACK=").Append(_animator.GetBool(AttackHash)).Append(" GROUNDED=").Append(_animator.GetBool(GroundedHash));
        }
        if (_flagellant.Inputs != null) text.Append(", input=").Append(_flagellant.Inputs.HorizontalInput.ToString("0.00"));
        text.Append(", sensors: vision=").Append(DescribeSensor(_visualSensor)).Append(" hearing=").Append(DescribeSensor(_hearingSensor));
        return text.ToString();
    }

    private static readonly string[] StateNames = { "Idle", "Walk", "Attack", "Hurt", "Overthrow", "Get", "Death", "ParryReaction", "Start", "Falling", "Landing" };

    private static string DescribeState(int hash)
    {
        foreach (string name in StateNames)
            if (Animator.StringToHash(name) == hash) return name;
        return "other(" + hash + ")";
    }

    // Which players the sensor contains by the bridge's position test (local tested the same way).
    private static string DescribeSensor(Collider2D sensor)
    {
        if (sensor == null) return "none";
        var names = new List<string>();
        if (Core.Logic.Penitent != null && EnemyRemotePerception.IsPuppetInSensor(Core.Logic.Penitent.gameObject, sensor)) names.Add("local");
        if (Main.Multiplayer != null && Main.Multiplayer.OtherPlayerManager != null)
            foreach (var player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
                if (player != null && player.gameObject.activeInHierarchy && EnemyRemotePerception.IsPuppetInSensor(player.gameObject, sensor))
                    names.Add(player.gameObject.name);
        return names.Count == 0 ? "[]" : "[" + string.Join(",", names.ToArray()) + "]";
    }

    internal static FlagellantEnemySyncHandler FindHandler(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<FlagellantEnemySyncHandler>();
    }
}

/// <summary>
/// Online: vanilla Alive (the parry recovery) leaves GotParry on, which the parry core reads as the
/// stagger; clear it. A follower's recovery must not rewrite the authority's health (Alive sets life
/// to half the base).
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantBehaviour), nameof(FlagellantBehaviour.Alive))]
internal static class FlagellantAlivePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(FlagellantBehaviour __instance, out float __state)
    {
        __state = -1f;
        FlagellantEnemySyncHandler handler = FlagellantEnemySyncHandler.FindHandler(__instance);
        if (handler != null && !handler.IsAuthorityCopy && handler.Enemy != null) __state = handler.Enemy.CurrentLife;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(FlagellantBehaviour __instance, float __state)
    {
        FlagellantEnemySyncHandler handler = FlagellantEnemySyncHandler.FindHandler(__instance);
        if (handler == null) return;
        __instance.GotParry = false;
        if (__state >= 0f && handler.Enemy != null) handler.Enemy.CurrentLife = __state;
    }
}

/// <summary>
/// Authority: forwards each native attack (Attack state entered) to followers. The Attack clip loops
/// while ATTACK stays on (vanilla re-aims at each loop start), so later swings in the same state are
/// sent by <see cref="FlagellantAttackSwingSyncPatch"/>.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantAttackBehaviour), nameof(FlagellantAttackBehaviour.OnStateEnter),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class FlagellantAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(Animator animator)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return;
        FlagellantEnemy flagellant = animator.GetComponentInParent<FlagellantEnemy>();
        if (flagellant == null) return;
        FlagellantEnemySyncHandler handler = flagellant.GetComponent<FlagellantEnemySyncHandler>();
        if (handler == null || handler.IsReplayingRemoteAttack) return;
        EnemySync sync = flagellant.GetComponent<EnemySync>();
        if (sync == null || !sync.IsAuthority) return;
        handler.NoteAttackStateEntered();
        sync.NotifyNativeAttackStarted();
    }
}

/// <summary>
/// Authority: a new loop of the Attack clip with ATTACK still on is another swing (a player who
/// rolls through to its other side and stays in range keeps it in the state). Followers would
/// otherwise see only the first swing and go idle. Runs only while the Attack state plays.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantAttackBehaviour), nameof(FlagellantAttackBehaviour.OnStateUpdate),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class FlagellantAttackSwingSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(Animator animator, AnimatorStateInfo stateInfo)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return;
        FlagellantEnemySyncHandler handler = FlagellantEnemySyncHandler.FindByAnimator(animator);
        if (handler == null || !handler.TakeNewSwing(animator, stateInfo)) return;
        EnemySync sync = handler.GetComponent<EnemySync>();
        if (sync != null && sync.IsAuthority) sync.NotifyNativeAttackStarted();
    }
}

/// <summary>
/// Follower: the attack clip turns toward Enemy.Target (its local Penitent) during its first tenth.
/// Facing comes from the authority there, so only the IsAttacking flag is kept.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantAttackBehaviour), nameof(FlagellantAttackBehaviour.OnStateUpdate),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class FlagellantFollowerAttackLookPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(Animator animator)
    {
        FlagellantEnemySyncHandler handler = FlagellantEnemySyncHandler.FindFollower(animator);
        if (handler == null) return true;
        if (handler.Enemy != null && !handler.Enemy.IsAttacking) handler.Enemy.IsAttacking = true;
        return false;
    }
}

/// <summary>Follower: the attack clip's forward step comes from the snapshots.</summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantAttackAnimations), nameof(FlagellantAttackAnimations.MoveFlagellant))]
internal static class FlagellantFollowerAttackStepPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(FlagellantAttackAnimations __instance) => !FlagellantEnemySyncHandler.IsFollowerCopy(__instance);
}

/// <summary>Follower: the heavy-hit knock-back comes from the snapshots.</summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantEnemy), nameof(FlagellantEnemy.HitDisplacement))]
internal static class FlagellantFollowerHitDisplacementPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(FlagellantEnemy __instance) => !FlagellantEnemySyncHandler.IsFollowerCopy(__instance);
}

/// <summary>
/// Follower: vanilla Damage turns the flagellant toward the attacker (its local Penitent). Facing
/// comes from the snapshots, so the hit keeps the facing it had.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(FlagellantEnemy), nameof(FlagellantEnemy.Damage), new[] { typeof(Hit) })]
internal static class FlagellantFollowerHitFacingPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(FlagellantEnemy __instance, out EntityOrientation __state)
    {
        __state = __instance.Status.Orientation;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(FlagellantEnemy __instance, EntityOrientation __state)
    {
        if (__instance.Status.Orientation != __state && !__instance.Status.Dead && FlagellantEnemySyncHandler.IsFollowerCopy(__instance))
            __instance.SetOrientation(__state);
    }
}
