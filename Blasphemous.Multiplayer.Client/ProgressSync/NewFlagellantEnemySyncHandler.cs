using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.NewFlagellant;
using Gameplay.GameControllers.Enemies.NewFlagellant.AI;
using Gameplay.GameControllers.Enemies.NewFlagellant.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using NewFlagellantEnemy = Gameplay.GameControllers.Enemies.NewFlagellant.NewFlagellant;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the flagellant (<see cref="NewFlagellantEnemy"/>, prefabs Flagellant and
/// NewFlagellant / EN01). FlagellantVariant_B and OldFlagellant use the older Flagellant class and
/// are not covered.
///
/// No tree: NewFlagellantBehaviour.OnUpdate and a code StateMachine run Idle, Patrol (WALK bool),
/// Chase (RUN bool), Attack, Hurt, Falling and Death (the last also serves as the parry pause). All
/// of them read Enemy.Target (the committed player) live, and the vision cone sees puppets
/// (<see cref="VisionConeRemotePlayerPatch"/>). In range, the Attack state picks the fast attack
/// (FASTATTACK trigger) one time in three, otherwise the heavy one (ATTACK), on a 2 s cooldown; the
/// clips' events hit with that attack's weapon and step the flagellant forward (EntityDisplacement).
///
/// Followers turn the behaviour and the state machine off. The snapshot's walking flag is the WALK
/// bool and SpecialState carries the rest: 1 running, 2-5 an attack (heavy or fast, in two
/// alternating sets so that back-to-back attacks still read as a change), 6 parried, 7 falling.
/// A new attack value replays that attack; the follower's own clip events hit its local Penitent.
/// The forward step comes from the snapshots: the follower's own step is skipped
/// (<see cref="NewFlagellantFollowerDisplacementPatch"/>; the unused dash likewise), as is the hurt
/// turn toward its local Penitent (<see cref="NewFlagellantFollowerLookPatch"/>), since facing comes
/// from snapshots.
///
/// Hits play HURT (vanilla flinches even mid-attack) and blink. Parry is two-way through the shared
/// parry core (<see cref="EnemyParrySync"/>; this class is its <see cref="IEnemyParryPresentation"/>).
/// Vanilla Parry sets IS_PARRIED (the stagger) and a 2 s timer (maxParryTime) that holds the AI in its
/// pause state, also after a riposte, which only clears IS_PARRIED. A follower's behaviour is off, so
/// the handler runs that timer for this client's own parry. The host mirrors a guest's parry: IS_PARRIED
/// and the timer, whose final recovery step is held while mirroring
/// (<see cref="NewFlagellantParryCounterPatch"/>). A parry on the authority's copy reaches followers as
/// SpecialState 6.
/// Death plays DEATH once (Any State can restart it); the clip's Dispose event deactivates the
/// flagellant. Executable: online, execution is disabled until the execution chain is synced.
/// </summary>
public sealed class NewFlagellantEnemySyncHandler : EnemySyncHandler, IEnemyParryPresentation
{
    private const byte PresentationNormal = 0;
    private const byte PresentationRun = 1;
    // Attack values: heavy = 2 + 2 * set, fast = 3 + 2 * set; the set flips on every attack.
    private const byte PresentationHeavyAttack = 2;
    private const byte PresentationFastAttack = 3;
    private const byte PresentationLastAttack = 5;
    private const byte PresentationParried = 6;
    private const byte PresentationFalling = 7;
    private const byte PresentationUnknown = 255;

    private static readonly int WalkHash = Animator.StringToHash("WALK");
    private static readonly int RunHash = Animator.StringToHash("RUN");
    private static readonly int ParriedHash = Animator.StringToHash("IS_PARRIED");
    private static readonly int FastAttackTriggerHash = Animator.StringToHash("FASTATTACK");
    private static readonly int FallTriggerHash = Animator.StringToHash("FALL");
    private static readonly int LandTriggerHash = Animator.StringToHash("LAND");
    private static readonly int AttackStateHash = Animator.StringToHash("Attack");
    private static readonly int FastAttackStateHash = Animator.StringToHash("FastAttack");
    private static readonly int ParryStateHash = Animator.StringToHash("ParryReaction");
    private static readonly int StartFallingStateHash = Animator.StringToHash("Start Falling");
    private static readonly int FallingStateHash = Animator.StringToHash("Falling");
    private static readonly int DeathStateHash = Animator.StringToHash("Death");

    private NewFlagellantEnemy _flagellant;
    private NewFlagellantBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _mirroredWalking;
    private byte _appliedState = PresentationUnknown;
    private int _attackSerial;
    private float _localParryRemaining;
    private byte _latestState = PresentationUnknown;
    private EnemyParrySync _parry;

    // Loaded on first use inside the dump's try, so a lookup failure cannot break the handler.
    private static class DebugRefs
    {
        internal static readonly AccessTools.FieldRef<NewFlagellantBehaviour, float> AttackCooldown = AccessTools.FieldRefAccess<NewFlagellantBehaviour, float>("_attackCD");
        internal static readonly AccessTools.FieldRef<NewFlagellantBehaviour, float> RememberTime = AccessTools.FieldRefAccess<NewFlagellantBehaviour, float>("rememberTime");
    }

    // dbg enemies: the state machine's state and what it gates on, to find why it stands still.
    internal override string DescribeAiForDebug()
    {
        if (_flagellant == null) return "no flagellant";
        var text = new System.Text.StringBuilder();
        try
        {
            var state = _flagellant.StateMachine != null ? _flagellant.StateMachine.GetCurrentState : null;
            text.Append("state=").Append(state == null ? "none" : state.GetType().Name);
            GameObject target = _flagellant.Target;
            text.Append(", target=").Append(target == null ? "null" : target.name);
            text.Append(", distToTarget=").Append(_flagellant.DistanceToTarget.ToString("0.00"));
            text.Append(", facing=").Append(_flagellant.Status.Orientation);
            if (_behaviour != null)
            {
                text.Append(", behaviourEnabled=").Append(_behaviour.enabled);
                text.Append(", attackCD=").Append(DebugRefs.AttackCooldown(_behaviour).ToString("0.00"));
                text.Append(", remember=").Append(DebugRefs.RememberTime(_behaviour).ToString("0.00"));
                text.Append(", canSee=").Append(target != null && _behaviour.CanSeeTarget());
                text.Append(", canReach=").Append(_behaviour.CanReachPlayer());
            }
            Animator animator = _flagellant.Animator;
            if (animator != null)
            {
                AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
                AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
                text.Append(", clip=").Append(clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "none")
                    .Append('@').Append(info.normalizedTime.ToString("0.00"));
            }
            text.Append(", lerping=").Append(_flagellant.MotionLerper != null && _flagellant.MotionLerper.IsLerping);
        }
        catch (System.Exception e) { text.Append(" error:").Append(e.GetType().Name); }
        return text.ToString();
    }

    // NewFlagellantBehaviour._parryRecoverTime: the vanilla pause after a parry (private).
    private static readonly AccessTools.FieldRef<NewFlagellantBehaviour, float> ParryRecoverTimeRef =
        AccessTools.FieldRefAccess<NewFlagellantBehaviour, float>("_parryRecoverTime");

    protected override void OnAttach()
    {
        _flagellant = Enemy as NewFlagellantEnemy;
        if (_flagellant == null) return;
        _parry ??= new EnemyParrySync(_flagellant, this);
        _behaviour = _flagellant.NewFlagellantBehaviour != null
            ? _flagellant.NewFlagellantBehaviour
            : _flagellant.GetComponent<NewFlagellantBehaviour>();
    }

    internal override bool IsWalking
    {
        get
        {
            Animator animator = _flagellant == null ? null : _flagellant.Animator;
            return animator != null && animator.GetBool(WalkHash);
        }
    }

    // HURT is played directly, not as EntityStates.Hurt, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _flagellant == null || _flagellant.Status.Dead;

    private static bool IsAttack(byte state) => state >= PresentationHeavyAttack && state <= PresentationLastAttack;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _flagellant == null ? null : _flagellant.Animator;
            if (animator == null) return PresentationNormal;
            if (animator.GetBool(ParriedHash)) return PresentationParried;
            int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            int set = (_attackSerial & 1) * 2;
            if (current == AttackStateHash) return (byte)(PresentationHeavyAttack + set);
            if (current == FastAttackStateHash) return (byte)(PresentationFastAttack + set);
            if (current == StartFallingStateHash || current == FallingStateHash) return PresentationFalling;
            return animator.GetBool(RunHash) ? PresentationRun : PresentationNormal;
        }
    }

    /// <summary>An attack clip started on this copy (NewFlagellantAttackBehaviour.OnStateEnter).</summary>
    internal void NoteAttackStateEntered()
    {
        if (_isAuthority) _attackSerial++;
    }

    internal override EnemyParrySync ParrySync => _parry;
    internal override bool PrefersReachableTargets => true;

    internal override void OnAuthorityContextChanged(string reason)
    {
        _appliedState = PresentationUnknown;
    }

    internal override void SetAuthority(bool authority)
    {
        if (_flagellant == null) return;
        _parry.SetAuthority(authority);
        _isAuthority = authority;
        _appliedState = PresentationUnknown;
        _localParryRemaining = 0f;
        _mirroredWalking = false;

        if (!authority)
        {
            if (_behaviour != null) _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _flagellant.Target = Core.Logic.Penitent.gameObject;
            // A parry held by this copy as authority would never be released; snapshots re-apply
            // the new authority's state.
            if (!IsDead && _flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.IsParried(isParried: false);
        }

        bool run = authority && !IsDead;
        if (_behaviour != null) _behaviour.enabled = run;
        if (_flagellant.StateMachine != null) _flagellant.StateMachine.enabled = run;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_flagellant != null && target != null) _flagellant.Target = target;
    }

    internal override void OnSyncUpdate()
    {
        _parry?.Tick();
        // Follower: this client's own parry recovers on the handler's timer (vanilla
        // NewFlagellantBehaviour.CheckParryCounter; the behaviour is off here). Its end is this
        // player's recovery even while the host mirrors it as SpecialState 6: the core then reports it.
        if (_localParryRemaining <= 0f) return;
        _localParryRemaining -= Time.deltaTime;
        if (_localParryRemaining > 0f) return;
        _localParryRemaining = 0f;
        if (_isAuthority || IsDead || _flagellant.AnimatorInyector == null) return;
        _flagellant.AnimatorInyector.IsParried(isParried: false);
    }

    /// <summary>A local player parried this follower copy; vanilla Parry already set IS_PARRIED.</summary>
    internal void NoteLocalParry()
    {
        if (_isAuthority || _behaviour == null || IsDead) return;
        _localParryRemaining = Mathf.Max(_behaviour.maxParryTime, 0.01f);
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_flagellant == null || IsDead) return;
        _flagellant.entityCurrentState = (EntityStates)state;
        _mirroredWalking = walking;
        // Vanilla LookAtTarget: an instant turn (facing and sprite flip), no turn clip.
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_flagellant.Status.Orientation != facing) _flagellant.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state > PresentationFalling) return;
        _latestState = state;
        NewFlagellantAnimatorInyector animator = _flagellant.AnimatorInyector;
        if (animator == null) return;

        // Locomotion follows every snapshot: the walking flag can change while the state stays 0.
        // The authority lowers both bools whenever it attacks, staggers, hurts or falls.
        animator.Run(state == PresentationRun);
        animator.Walk(state == PresentationNormal && _mirroredWalking);

        if (state == _appliedState) return;
        byte previous = _appliedState;
        _appliedState = state;
        bool reset = previous == PresentationUnknown;

        bool parried = state == PresentationParried;
        if (parried && previous != PresentationParried)
        {
            EnterMirroredParry();
        }
        else if (!parried && (previous == PresentationParried || reset) && _localParryRemaining <= 0f)
        {
            // A parry this client's player landed on its own copy keeps its own timer.
            animator.IsParried(isParried: false);
        }

        if (IsAttack(state))
        {
            // Any change into an attack value is a new attack. On a reset the authority's attack is
            // already under way, and a late replay would hit the local player late, so it is skipped;
            // a copy staggered by its local player does not attack either (the trigger would wait).
            if (!reset && _localParryRemaining <= 0f) StartAttack(fast: ((state - PresentationHeavyAttack) & 1) == 1);
        }
        else if (reset || IsAttack(previous))
        {
            // The authority's attack is over: drop a replayed trigger that has not fired yet.
            ClearAttackTriggers();
        }

        bool falling = state == PresentationFalling;
        if (falling && previous != PresentationFalling) EnterFall();
        else if (!falling && previous == PresentationFalling) Land();
    }

    private void StartAttack(bool fast)
    {
        NewFlagellantAnimatorInyector animator = _flagellant.AnimatorInyector;
        ClearAttackTriggers();
        if (fast) animator.FastAttack();
        else animator.Attack();
    }

    // ATTACK is a trigger that vanilla sets with SetBool, so StopAttack resets it.
    private void ClearAttackTriggers()
    {
        if (_flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.StopAttack();
        Animator animator = _flagellant.Animator;
        if (animator != null) animator.ResetTrigger(FastAttackTriggerHash);
    }

    private void EnterMirroredParry()
    {
        ClearAttackTriggers();
        _flagellant.AnimatorInyector.IsParried(isParried: true);
        // ParryReaction is reached only from the attack states (vanilla parries land mid-attack). A
        // follower whose replayed attack has not started, or has already ended, is put there directly.
        Animator animator = _flagellant.Animator;
        if (animator == null) return;
        int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (current != AttackStateHash && current != FastAttackStateHash && current != ParryStateHash)
            animator.Play("ParryReaction", 0, 0f);
    }

    // Vanilla NewFlagellantFallingState: FALL on entry, LAND on exit.
    private void EnterFall()
    {
        ClearAttackTriggers();
        Animator animator = _flagellant.Animator;
        if (animator != null) animator.ResetTrigger(LandTriggerHash);
        _flagellant.AnimatorInyector.Falling();
    }

    private void Land()
    {
        Animator animator = _flagellant.Animator;
        if (animator != null) animator.ResetTrigger(FallTriggerHash);
        _flagellant.AnimatorInyector.Landing();
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_flagellant == null || IsDead) return;
        _parry.OnRemoteHit();
        // Vanilla Behaviour.Damage: hurt unless attacking (flinchDuringAttacks is on in both prefabs).
        if (_behaviour == null || !_flagellant.IsAttacking || _behaviour.flinchDuringAttacks)
        {
            // A replayed attack waiting to start would fire once the hurt clip ends.
            ClearAttackTriggers();
            if (_flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.Hurt();
        }
        Blink();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_flagellant == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }

        // Vanilla NewFlagellant.Damage after the life change (execution is disabled online). A riposte
        // on a mirrored stagger ends the mirror; the vanilla timer then finishes the pause.
        _parry.OnAuthoritativeHit();
        if (_behaviour != null)
        {
            if (_behaviour.GotParry)
            {
                _behaviour.GotParry = false;
                _behaviour.ResetParryRecover();
            }
            _behaviour.Damage();
        }
        if (_flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.IsParried(isParried: false);
        Blink();
    }

    private void Blink()
    {
        if (_flagellant.MasterShaderEffects != null) _flagellant.MasterShaderEffects.DamageEffectBlink(0f, 0.07f);
    }

    internal override void ApplyDeath()
    {
        if (_flagellant == null || _deathPlayed) return;
        _deathPlayed = true;
        _localParryRemaining = 0f;
        _parry.OnDeath();
        if (_behaviour != null) _behaviour.StopMovement();
        _flagellant.IsAttacking = false;

        NewFlagellantAnimatorInyector animator = _flagellant.AnimatorInyector;
        if (animator == null) return;
        animator.Run(run: false);
        animator.Walk(walk: false);
        ClearAttackTriggers();
        // Vanilla Damage on death: AnimatorInyector.Death() (clears IS_PARRIED, DEATH). Any State can
        // restart the Death clip, so a copy already playing it is left alone.
        Animator unityAnimator = _flagellant.Animator;
        if (unityAnimator != null && unityAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == DeathStateHash) return;
        animator.Death();
    }

    // ---- Parry presentation (EnemyParrySync) ---------------------------------------------------

    // The stagger is IS_PARRIED: vanilla Parry does not set GotParry (only Execution does).
    bool IEnemyParryPresentation.IsParried
    {
        get
        {
            Animator animator = _flagellant == null ? null : _flagellant.Animator;
            return animator != null && animator.GetBool(ParriedHash);
        }
    }

    // What vanilla NewFlagellantBehaviour.Parry does, without calling it (no camera shake: that is the
    // parrying player's): stop attacking, stagger, start the pause timer.
    void IEnemyParryPresentation.BeginParryMirror()
    {
        if (_behaviour == null || _flagellant.AnimatorInyector == null) return;
        _flagellant.IsAttacking = false;
        ParryRecoverTimeRef(_behaviour) = Mathf.Max(_behaviour.maxParryTime, 0.01f);
        EnterMirroredParry();
    }

    // The owner recovered: vanilla CheckParryCounter's recovery (IS_PARRIED off, Idle state), run by
    // the behaviour on its next update from a just-expired timer.
    void IEnemyParryPresentation.EndParryMirror(bool restore)
    {
        if (!restore || _behaviour == null || IsDead) return;
        if (_flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.IsParried(isParried: false);
        ParryRecoverTimeRef(_behaviour) = -0.001f;
    }

    // What NewFlagellant.Damage does to a parried flagellant: the stagger ends; the pause timer runs on.
    bool IEnemyParryPresentation.ApplyParriedHit()
    {
        if (_flagellant.AnimatorInyector != null) _flagellant.AnimatorInyector.IsParried(isParried: false);
        return true;
    }

    // Own riposte or own timer: nothing more (the timer keeps the vanilla pause). The authority's hit:
    // drop the own timer and take the authority's current state now.
    void IEnemyParryPresentation.OnOwnedParryEnded(bool byAuthority)
    {
        if (!byAuthority) return;
        _localParryRemaining = 0f;
        _appliedState = PresentationUnknown;
        if (_latestState != PresentationUnknown && _latestState != PresentationParried) ApplySpecialState(_latestState, null);
    }

    // Host mirroring a guest's parry: vanilla's timer counts down but must not finish the recovery.
    internal bool HoldParryRecovery => _isAuthority && _parry != null && _parry.SuppressNativeRecovery;

    internal static NewFlagellantEnemySyncHandler FindHandler(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponent<NewFlagellantEnemySyncHandler>();
    }

    internal static NewFlagellantEnemySyncHandler FindFollowerHandler(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        NewFlagellantEnemySyncHandler handler = component.GetComponent<NewFlagellantEnemySyncHandler>();
        return handler != null && handler.IsFollowerCopy ? handler : null;
    }
}

/// <summary>
/// Counts attack clip starts on the authority, which flips the attack values sent as SpecialState so
/// that two attacks in a row with no snapshot between them still replay twice.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(NewFlagellantAttackBehaviour), nameof(NewFlagellantAttackBehaviour.OnStateEnter),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class NewFlagellantAttackStatePatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(Animator animator)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return;
        NewFlagellantEnemySyncHandler handler = animator.GetComponentInParent<NewFlagellantEnemySyncHandler>();
        if (handler != null) handler.NoteAttackStateEntered();
    }
}

/// <summary>
/// The attack clips' AnimationEvent_AttackDisplacement steps the flagellant forward with a tween. A
/// follower takes that step from the snapshots, so its own tween (which would fight them) is skipped.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(NewFlagellantBehaviour), nameof(NewFlagellantBehaviour.AttackDisplacement))]
internal static class NewFlagellantFollowerDisplacementPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(NewFlagellantBehaviour __instance) =>
        NewFlagellantEnemySyncHandler.FindFollowerHandler(__instance) == null;
}

/// <summary>
/// The inyector's TriggerDash event starts a MotionLerper lunge. The controller has no dash state,
/// so no clip is known to send it; if one does, a follower takes the movement from the snapshots.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(NewFlagellantBehaviour), nameof(NewFlagellantBehaviour.Dash))]
internal static class NewFlagellantFollowerDashPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(NewFlagellantBehaviour __instance) =>
        NewFlagellantEnemySyncHandler.FindFollowerHandler(__instance) == null;
}

/// <summary>
/// Vanilla hurt turns the flagellant toward Enemy.Target, which on a follower is its local Penitent.
/// Facing comes from the snapshots there, so a follower hit by its local player does not flip back
/// and forth.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(NewFlagellantBehaviour), nameof(NewFlagellantBehaviour.LookAtPenitent))]
internal static class NewFlagellantFollowerLookPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(NewFlagellantBehaviour __instance) =>
        NewFlagellantEnemySyncHandler.FindFollowerHandler(__instance) == null;
}

/// <summary>
/// Host mirroring a guest's parry: vanilla CheckParryCounter counts the pause down as usual but must
/// not run its recovery (IS_PARRIED off, Idle state) while mirroring: only the owner ends the stagger.
/// The step that would cross zero is skipped, so the timer waits just above it.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(NewFlagellantBehaviour), "CheckParryCounter")]
internal static class NewFlagellantParryCounterPatch
{
    private static readonly HarmonyLib.AccessTools.FieldRef<NewFlagellantBehaviour, float> ParryRecoverTimeRef =
        HarmonyLib.AccessTools.FieldRefAccess<NewFlagellantBehaviour, float>("_parryRecoverTime");

    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(NewFlagellantBehaviour __instance)
    {
        NewFlagellantEnemySyncHandler handler = NewFlagellantEnemySyncHandler.FindHandler(__instance);
        if (handler == null || !handler.HoldParryRecovery) return true;
        return ParryRecoverTimeRef(__instance) - Time.deltaTime > 0f;
    }
}

/// <summary>A follower copy parried by its local player recovers on the handler's timer.</summary>
[HarmonyLib.HarmonyPatch(typeof(NewFlagellantBehaviour), nameof(NewFlagellantBehaviour.Parry))]
internal static class NewFlagellantFollowerParryPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(NewFlagellantBehaviour __instance)
    {
        NewFlagellantEnemySyncHandler handler = NewFlagellantEnemySyncHandler.FindFollowerHandler(__instance);
        if (handler != null) handler.NoteLocalParry();
    }
}
