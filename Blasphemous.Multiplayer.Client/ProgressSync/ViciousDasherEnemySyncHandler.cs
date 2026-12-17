using Blasphemous.Multiplayer.Client.Network;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.ViciousDasher.AI;
using Gameplay.GameControllers.Enemies.ViciousDasher.Animator;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using ViciousDasherEnemy = Gameplay.GameControllers.Enemies.ViciousDasher.ViciousDasher;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the vicious dasher (<see cref="ViciousDasherEnemy"/>, prefab ViciousDasher /
/// EN26).
///
/// No behaviour tree: ViciousDasherBehaviour.OnUpdate switches a code StateMachine between Idle,
/// Attack and Death (the last one also serves as the parry/recover pause). While it sees Enemy.Target
/// (the committed player; puppets through <see cref="VisionConeRemotePlayerPatch"/>) it faces it and
/// dashes: the DASH clip's TriggerDash event starts a MotionLerper lunge of DistanceToTarget - 1
/// along its facing (0.35 s), during which vanilla turns the ghost trail on and its damage area off
/// (it cannot be hit). Close to the target it holds the ATTACK bool: an Attack1/Attack2 loop whose
/// AttackEvent hits with its weapon. A parry sets IS_PARRIED (vanilla ParryBehaviour recovers it
/// after a second through Behaviour.Alive).
///
/// Followers turn the behaviour and the state machine off and mirror SpecialState: 1 dash wind-up
/// (DASH clip), 2 lunge (also the ghost trail and damage area off, as the lerper's callbacks do),
/// 3 attack loop (ATTACK held; the follower's own clip events hit its local Penitent), 4 parried.
/// The lunge's movement comes from the snapshots: the follower's TriggerDash is skipped
/// (<see cref="ViciousDasherFollowerDashPatch"/>), so its own lerper never fights them. Facing is an
/// instant turn, as vanilla LookAtTarget.
///
/// Parry is two-way (PARRY_EXECUTION_SYNC_PLAN.md step 1). The player who parries owns the episode:
/// their copy runs the vanilla stagger and recovery. A follower owner reports parried (1) to the
/// scene host, then normal (0) when its copy recovers (Alive) or its riposte ends the stagger. The
/// host mirrors it on the authority copy without native calls: GotParry (the AI then holds in its
/// pause state, as after a native parry) and IS_PARRIED (the stagger, which the snapshots carry to
/// every follower). The mirror's own animator recovery is suppressed; it ends on the owner's 0, on a
/// hit (the relayed riposte ends it the vanilla way, with the one-second pause), when the owner
/// leaves, or when this copy stops being the authority. The vanilla recovery (Alive) also rewrites
/// life to half of base, which a follower must not do to the synced life
/// (<see cref="ViciousDasherAlivePatch"/>). Hits flash. Death plays the DEATH
/// clip once (its Dispose event deactivates the dasher). Executable: online, execution is disabled
/// until the execution chain is synced.
/// </summary>
public sealed class ViciousDasherEnemySyncHandler : EnemySyncHandler
{
    private const byte PresentationIdle = 0;
    private const byte PresentationDashWindUp = 1;
    private const byte PresentationLunge = 2;
    private const byte PresentationAttack = 3;
    private const byte PresentationParried = 4;
    private const byte PresentationUnknown = 255;

    private static readonly int AttackHash = Animator.StringToHash("ATTACK");
    private static readonly int ParriedHash = Animator.StringToHash("IS_PARRIED");

    private ViciousDasherEnemy _dasher;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _loggedFirstAuthority;
    private byte _appliedState = PresentationUnknown;

    // ViciousDasherBehaviour.ResetParryRecover: the pause after a hit ends a parry stagger.
    private const float LocalParryRecoverSeconds = 1f;
    private float _localRecoverUntil;
    private byte _latestState = PresentationUnknown;

    // Two-way parry. Owner side: this follower's player parried its copy and reported 1 to the host.
    // Host side: the player whose parry this authority copy mirrors (null when none).
    private bool _ownsLocalParry;
    private string _mirroredParryOwner;
    private float _nextMirrorOwnerCheck;
    private const float MirrorOwnerCheckInterval = 0.5f;

    protected override void OnAttach()
    {
        _dasher = Enemy as ViciousDasherEnemy;
    }

    internal override bool IsWalking => false;
    // No hurt animation, only a flash, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _dasher == null || _dasher.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _dasher == null ? null : _dasher.Animator;
            if (animator == null) return PresentationIdle;
            if (animator.GetBool(ParriedHash)) return PresentationParried;
            if (_dasher.MotionLerper != null && _dasher.MotionLerper.IsLerping) return PresentationLunge;
            if (animator.GetCurrentAnimatorStateInfo(0).IsName("Dash")) return PresentationDashWindUp;
            return animator.GetBool(AttackHash) ? PresentationAttack : PresentationIdle;
        }
    }

    internal override bool SupportsCombatStateSync => true;
    internal override byte CombatState =>
        _mirroredParryOwner != null || (_dasher != null && _dasher.ViciousDasherBehaviour != null && _dasher.ViciousDasherBehaviour.GotParry)
            ? CombatStateParried
            : CombatStateNormal;

    // While mirroring a guest's parry, the stagger state's own timer (ParryBehaviour → Alive) must not
    // end it: only the owner does.
    internal bool SuppressNativeParryRecovery => _isAuthority && _mirroredParryOwner != null;

    // Unlike the WheelCarrier, a context change alone does not drop a host mirror: it also fires
    // when a peer starts or stops publishing. Losing authority (SetAuthority) and the owner leaving do.
    internal override void OnAuthorityContextChanged(string reason)
    {
        _appliedState = PresentationUnknown;
        _localRecoverUntil = 0f;
    }

    internal override void OnSyncUpdate()
    {
        if (_localRecoverUntil > 0f && Time.time >= _localRecoverUntil) EndLocalRecover();
        if (_mirroredParryOwner != null) TickParryMirror();
    }

    /// <summary>
    /// Host: a guest reported its parry (1) or its recovery (0) on its copy. Presentation only: no
    /// native Parry or Alive (hard rules). Execution (2) stays off online for the dasher.
    /// </summary>
    internal override void ApplyRemoteCombatState(byte state, byte orientation, string ownerName)
    {
        if (!_isAuthority || IsDead || string.IsNullOrEmpty(ownerName)) return;
        ViciousDasherBehaviour behaviour = _dasher.ViciousDasherBehaviour;
        if (behaviour == null) return;

        if (state == CombatStateNormal)
        {
            if (_mirroredParryOwner == ownerName) EndParryMirror("owner recovered", restore: true);
            return;
        }
        if (state != CombatStateParried) return;
        if (_mirroredParryOwner != null)
        {
            // A repeat, or a second guest parrying the same stagger: the latest parrier owns it.
            _mirroredParryOwner = ownerName;
            return;
        }
        // The host's own player parried it natively: that episode is the host's.
        if (behaviour.GotParry) return;
        BeginParryMirror(ownerName, behaviour);
    }

    private void BeginParryMirror(string ownerName, ViciousDasherBehaviour behaviour)
    {
        _mirroredParryOwner = ownerName;
        _nextMirrorOwnerCheck = Time.unscaledTime + MirrorOwnerCheckInterval;
        // What vanilla Parry() does to the dasher, without calling it. Stop a lunge first: its stop
        // callbacks may raise IsAttacking and ATTACK, cleared right after.
        if (_dasher.MotionLerper != null && _dasher.MotionLerper.IsLerping) _dasher.MotionLerper.StopLerping();
        _dasher.IsAttacking = false;
        behaviour.GotParry = true;
        ViciousDasherAnimatorInyector animator = _dasher.AnimatorInjector;
        if (animator != null)
        {
            animator.StopAttack();
            animator.ResetDash();
            animator.IsParried(isParried: true);
        }
        SharedDiagnosticLogger.Info($"[CombatStateSync] ViciousDasher host mirrors parry by {ownerName} (presentation only), life={_dasher.CurrentLife:0.###}");
    }

    private void EndParryMirror(string reason, bool restore)
    {
        if (_mirroredParryOwner == null) return;
        string owner = _mirroredParryOwner;
        _mirroredParryOwner = null;
        ViciousDasherBehaviour behaviour = _dasher == null ? null : _dasher.ViciousDasherBehaviour;
        if (restore && !IsDead && behaviour != null && behaviour.GotParry)
        {
            // The owner's recovery (vanilla Alive) without its life rewrite: back to idle, AI resumes.
            behaviour.GotParry = false;
            if (_dasher.AnimatorInjector != null) _dasher.AnimatorInjector.IsParried(isParried: false);
        }
        SharedDiagnosticLogger.Info($"[CombatStateSync] ViciousDasher host mirror of {owner}'s parry ended: {reason}");
    }

    private void TickParryMirror()
    {
        if (IsDead)
        {
            EndParryMirror("enemy died", restore: false);
            return;
        }
        ViciousDasherBehaviour behaviour = _dasher.ViciousDasherBehaviour;
        if (behaviour == null || !behaviour.GotParry)
        {
            // A hit ended the stagger on this copy the vanilla way (the owner's relayed riposte, or the
            // host's own hit), with the one-second pause. The owner's 0 follows and is then a no-op.
            EndParryMirror("stagger ended by a hit", restore: false);
            return;
        }
        if (Time.unscaledTime < _nextMirrorOwnerCheck) return;
        _nextMirrorOwnerCheck = Time.unscaledTime + MirrorOwnerCheckInterval;
        if (!IsPlayerConnected(_mirroredParryOwner)) EndParryMirror("owner left the session", restore: true);
    }

    /// <summary>
    /// Vanilla <c>ViciousDasherBehaviour.Parry</c> ran on this copy: this client's player parried it.
    /// A follower owns the episode and reports it; on the host it replaces any mirror.
    /// </summary>
    internal void OnNativeParry()
    {
        if (_dasher == null || IsDead) return;
        if (_isAuthority)
        {
            if (_mirroredParryOwner != null) EndParryMirror("host parried natively", restore: false);
            return;
        }
        _ownsLocalParry = true;
        EnemyDeathSyncManager.ReportCombatStateChange(_dasher, CombatStateParried, "parry");
    }

    // Owner side: this client's stagger ended (recovery or riposte); the host ends its mirror.
    private void EndLocalParryOwnership(string source)
    {
        if (!_ownsLocalParry) return;
        _ownsLocalParry = false;
        if (!IsDead) EnemyDeathSyncManager.ReportCombatStateChange(_dasher, CombatStateNormal, source);
    }

    internal void OnFollowerNativeRecovery() => EndLocalParryOwnership("alive");

    /// <summary>
    /// Follower: this client's player parried the copy and their own hit (the automatic riposte) ended
    /// the stagger. Vanilla then idles for a second (Damage → ResetParryRecover → the state machine's
    /// pause state, which stops the attack), but a follower's state machine is off and the authority's
    /// copy, never parried, is still attacking: the mirrored ATTACK would restart the loop at once.
    /// Hold the vanilla pause locally, then take the authority's current state again. Presentation
    /// only, for the player who parried.
    /// </summary>
    internal void BeginLocalRecover()
    {
        if (_isAuthority || IsDead) return;
        EndLocalParryOwnership("riposte");
        _localRecoverUntil = Time.time + LocalParryRecoverSeconds;
        // TEMPORARY (DasherParryProbe): shows the fix engaging in the test logs.
        DasherParryProbe.Log($"Local recover pause started (follower riposte): {DasherParryProbe.Describe(_dasher)}");
        _dasher.IsAttacking = false;
        ViciousDasherAnimatorInyector animator = _dasher.AnimatorInjector;
        if (animator == null) return;
        animator.StopAttack();
        animator.ResetDash();
    }

    private void EndLocalRecover()
    {
        _localRecoverUntil = 0f;
        _appliedState = PresentationUnknown;
        DasherParryProbe.Log($"Local recover pause ended, re-applying authority state {_latestState}");
        if (_latestState != PresentationUnknown) ApplySpecialState(_latestState, null);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_dasher == null) return;
        // TEMPORARY (DasherParryProbe): authority changes, to see whether the parry failures follow a handoff.
        if (authority != _isAuthority || !_loggedFirstAuthority)
        {
            _loggedFirstAuthority = true;
            DasherParryProbe.Log($"SetAuthority({authority}) on {Main.Multiplayer?.PlayerName}: {DasherParryProbe.Describe(_dasher)}");
        }
        // A mirror belongs to the authority copy; a local parry this copy now owns natively needs no report.
        if (!authority) EndParryMirror("this copy is no longer the authority", restore: true);
        else _ownsLocalParry = false;
        _isAuthority = authority;
        _appliedState = PresentationUnknown;
        _localRecoverUntil = 0f;

        if (!authority)
        {
            // A lunge in progress would keep moving this copy against the snapshots. Its stop
            // callbacks may raise ATTACK; the next snapshot re-applies the authority's state.
            if (_dasher.MotionLerper != null && _dasher.MotionLerper.IsLerping) _dasher.MotionLerper.StopLerping();
            _dasher.IsAttacking = false;
            if (Core.Logic.Penitent != null) _dasher.Target = Core.Logic.Penitent.gameObject;
        }
        else if (!IsDead)
        {
            // Undo a mirrored lunge; the state machine drives the animator from here.
            SetLunging(false);
        }

        bool run = authority && !IsDead;
        if (_dasher.ViciousDasherBehaviour != null) _dasher.ViciousDasherBehaviour.enabled = run;
        if (_dasher.StateMachine != null) _dasher.StateMachine.enabled = run;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_dasher != null && target != null) _dasher.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_dasher == null || IsDead) return;
        _dasher.entityCurrentState = (EntityStates)state;
        // Vanilla LookAtTarget: an instant turn (facing and sprite flip), no turn clip.
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_dasher.Status.Orientation != facing) _dasher.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state > PresentationParried) return;
        _latestState = state;
        if (_localRecoverUntil > 0f)
        {
            // The authority moving on (a dash or a lunge) ends the local pause early: the snapshots
            // already move the copy, so it should look like it.
            if (state != PresentationDashWindUp && state != PresentationLunge) return;
            _localRecoverUntil = 0f;
            _appliedState = PresentationUnknown;
        }
        if (state == _appliedState) return;
        ViciousDasherAnimatorInyector animator = _dasher.AnimatorInjector;
        if (animator == null) return;

        byte previous = _appliedState;
        _appliedState = state;
        bool reset = previous == PresentationUnknown;

        // Only the mirrored parry is cleared here: a parry this client's player landed on its own
        // copy recovers through the vanilla parry state.
        bool parried = state == PresentationParried;
        if (reset || parried != (previous == PresentationParried)) animator.IsParried(parried);

        bool attacking = state == PresentationAttack;
        if (reset || attacking != (previous == PresentationAttack))
        {
            if (attacking)
            {
                animator.ResetDash();
                animator.Attack();
            }
            else
            {
                animator.StopAttack();
            }
        }

        bool dashing = state == PresentationDashWindUp || state == PresentationLunge;
        bool wasDashing = !reset && (previous == PresentationDashWindUp || previous == PresentationLunge);
        if (dashing && !wasDashing) animator.Dash();
        else if (!dashing && (wasDashing || reset)) animator.ResetDash();

        bool lunging = state == PresentationLunge;
        if (reset || lunging != (previous == PresentationLunge)) SetLunging(lunging);
    }

    // What the lerper's start/stop callbacks do on the authority (ViciousDasher.OnLerpStart/Stop).
    private void SetLunging(bool lunging)
    {
        if (_dasher.GhostSprites != null) _dasher.GhostSprites.EnableGhostTrail = lunging;
        if (_dasher.DamageArea != null && _dasher.DamageArea.DamageAreaCollider != null)
            _dasher.DamageArea.DamageAreaCollider.enabled = !lunging;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_dasher == null || IsDead || _dasher.ColorFlash == null) return;
        _dasher.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_dasher == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }

        // Vanilla ViciousDasher.Damage after the life change: a hit ends a parry stagger (with the
        // one-second recover pause) and flashes.
        ViciousDasherBehaviour behaviour = _dasher.ViciousDasherBehaviour;
        if (behaviour != null && behaviour.GotParry)
        {
            behaviour.GotParry = false;
            behaviour.ResetParryRecover();
        }
        if (_dasher.AnimatorInjector != null) _dasher.AnimatorInjector.IsParried(isParried: false);
        if (_dasher.ColorFlash != null) _dasher.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        if (_dasher == null || _deathPlayed) return;
        _deathPlayed = true;
        _localRecoverUntil = 0f;
        _ownsLocalParry = false;
        EndParryMirror("enemy died", restore: false);

        // Stop a lunge first: the lerper's stop callbacks turn the damage area back on and may raise
        // ATTACK, both undone below.
        if (_dasher.MotionLerper != null && _dasher.MotionLerper.IsLerping) _dasher.MotionLerper.StopLerping();
        _dasher.IsAttacking = false;
        if (_dasher.GhostSprites != null) _dasher.GhostSprites.EnableGhostTrail = false;
        if (_dasher.DamageArea != null && _dasher.DamageArea.DamageAreaCollider != null)
            _dasher.DamageArea.DamageAreaCollider.enabled = false;

        // Vanilla Damage on death: AnimatorInjector.Death() (clears IS_PARRIED, DEATH). The clip's
        // Dispose event deactivates the dasher.
        ViciousDasherAnimatorInyector animator = _dasher.AnimatorInjector;
        if (animator == null) return;
        animator.StopAttack();
        animator.ResetDash();
        animator.Death();
    }

    internal static ViciousDasherEnemySyncHandler FindHandler(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        ViciousDasherEnemy dasher = component.GetComponentInParent<ViciousDasherEnemy>();
        return dasher == null ? null : dasher.GetComponent<ViciousDasherEnemySyncHandler>();
    }

    internal static ViciousDasherEnemySyncHandler FindFollowerHandler(Component component)
    {
        ViciousDasherEnemySyncHandler handler = FindHandler(component);
        return handler != null && handler.IsFollowerCopy ? handler : null;
    }
}

/// <summary>
/// The DASH clip's TriggerDash event starts the lunge (MotionLerper). A follower plays the clip for
/// its look but takes the lunge's movement from the snapshots, so its own lunge is skipped.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ViciousDasherBehaviour), nameof(ViciousDasherBehaviour.Dash))]
internal static class ViciousDasherFollowerDashPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(ViciousDasherBehaviour __instance) =>
        ViciousDasherEnemySyncHandler.FindFollowerHandler(__instance) == null;
}

/// <summary>
/// Follower: a local hit that ends this client's own parry stagger starts the vanilla one-second
/// recover pause locally (<see cref="ViciousDasherEnemySyncHandler.BeginLocalRecover"/>).
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ViciousDasherEnemy), nameof(ViciousDasherEnemy.Damage), new[] { typeof(Hit) })]
internal static class ViciousDasherFollowerRecoverPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(ViciousDasherEnemy __instance, out bool __state)
    {
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindFollowerHandler(__instance);
        __state = handler != null && __instance.ViciousDasherBehaviour != null && __instance.ViciousDasherBehaviour.GotParry;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ViciousDasherEnemy __instance, bool __state)
    {
        // Vanilla ignores hits during a lunge; then the parry is still on and nothing changes.
        if (!__state || __instance == null || __instance.Status.Dead) return;
        if (__instance.ViciousDasherBehaviour != null && __instance.ViciousDasherBehaviour.GotParry) return;
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindFollowerHandler(__instance);
        if (handler != null) handler.BeginLocalRecover();
    }
}

/// <summary>
/// Vanilla parry recovery (the Parry state's ParryBehaviour → Behaviour.Alive):
/// - on the host mirroring a guest's parry it is skipped: only the owner ends the stagger;
/// - on a follower it runs, but its life rewrite (half of base) is undone, since the life is the
///   authority's; then the owner reports its recovery.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ViciousDasherBehaviour), nameof(ViciousDasherBehaviour.Alive))]
internal static class ViciousDasherAlivePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(ViciousDasherBehaviour __instance, out float __state)
    {
        __state = -1f;
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindHandler(__instance);
        if (handler == null) return true;
        if (handler.SuppressNativeParryRecovery) return false;
        if (handler.IsFollowerCopy && handler.Enemy != null) __state = handler.Enemy.CurrentLife;
        return true;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ViciousDasherBehaviour __instance, float __state)
    {
        if (__state < 0f || __instance == null) return;
        ViciousDasherEnemy dasher = __instance.GetComponentInParent<ViciousDasherEnemy>();
        if (dasher != null) dasher.CurrentLife = __state;
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindFollowerHandler(__instance);
        if (handler != null) handler.OnFollowerNativeRecovery();
    }
}

/// <summary>
/// This client's player parried the dasher (vanilla Parry ran on this copy): the owner side of the
/// two-way parry (<see cref="ViciousDasherEnemySyncHandler.OnNativeParry"/>).
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ViciousDasherBehaviour), nameof(ViciousDasherBehaviour.Parry))]
internal static class ViciousDasherParryReportPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ViciousDasherBehaviour __instance)
    {
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindHandler(__instance);
        if (handler != null) handler.OnNativeParry();
    }
}
