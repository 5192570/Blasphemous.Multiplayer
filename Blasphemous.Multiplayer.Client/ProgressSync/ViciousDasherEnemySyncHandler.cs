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
/// Parry is two-way through the shared parry core (<see cref="EnemyParrySync"/>; this class is its
/// <see cref="IEnemyParryPresentation"/>). The player who parries owns the stagger: their copy runs
/// the vanilla stagger and recovery (the Parry state's ParryBehaviour, 10 s, then Behaviour.Alive).
/// The host mirrors a guest's parry without native calls: GotParry (the AI then holds in its pause
/// state) and IS_PARRIED (the stagger, which the snapshots carry to every follower). After this
/// client's own riposte the follower holds vanilla's one-second recover pause locally
/// (<see cref="BeginLocalRecover"/>); after a plain recovery it does not. Alive also rewrites life to
/// half of base, which a follower must not do to the synced life
/// (<see cref="ViciousDasherAlivePatch"/>). Hits flash. Death plays the DEATH
/// clip once (its Dispose event deactivates the dasher). Executable: online, execution is disabled
/// until the execution chain is synced.
/// </summary>
public sealed class ViciousDasherEnemySyncHandler : EnemySyncHandler, IEnemyParryPresentation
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
    private byte _appliedState = PresentationUnknown;

    // ViciousDasherBehaviour.ResetParryRecover: the pause after a hit ends a parry stagger.
    private const float LocalParryRecoverSeconds = 1f;
    private float _localRecoverUntil;
    private byte _latestState = PresentationUnknown;

    private EnemyParrySync _parry;

    protected override void OnAttach()
    {
        _dasher = Enemy as ViciousDasherEnemy;
        if (_dasher != null) _parry ??= new EnemyParrySync(_dasher, this);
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

    internal override EnemyParrySync ParrySync => _parry;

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
        _parry?.Tick();
    }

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
        _localRecoverUntil = Time.time + LocalParryRecoverSeconds;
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
        if (_latestState != PresentationUnknown) ApplySpecialState(_latestState, null);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_dasher == null) return;
        // A mirror belongs to the authority copy; a local parry this copy now owns natively needs no report.
        _parry.SetAuthority(authority);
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
        if (_dasher == null || IsDead) return;
        if (_dasher.ColorFlash != null) _dasher.ColorFlash.TriggerColorFlash();
        _parry.OnRemoteHit();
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
        // one-second recover pause; see ApplyParriedHit) and flashes.
        _parry.OnAuthoritativeHit();
        if (_dasher.ColorFlash != null) _dasher.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        if (_dasher == null || _deathPlayed) return;
        _deathPlayed = true;
        _localRecoverUntil = 0f;
        _parry.OnDeath();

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

    // ---- Parry presentation (EnemyParrySync) ---------------------------------------------------

    bool IEnemyParryPresentation.IsParried =>
        _dasher != null && _dasher.ViciousDasherBehaviour != null && _dasher.ViciousDasherBehaviour.GotParry;

    // What vanilla Parry() does to the dasher, without calling it. Stop a lunge first: its stop
    // callbacks may raise IsAttacking and ATTACK, cleared right after.
    void IEnemyParryPresentation.BeginParryMirror()
    {
        ViciousDasherBehaviour behaviour = _dasher.ViciousDasherBehaviour;
        if (behaviour == null) return;
        if (_dasher.MotionLerper != null && _dasher.MotionLerper.IsLerping) _dasher.MotionLerper.StopLerping();
        _dasher.IsAttacking = false;
        behaviour.GotParry = true;
        ViciousDasherAnimatorInyector animator = _dasher.AnimatorInjector;
        if (animator == null) return;
        animator.StopAttack();
        animator.ResetDash();
        animator.IsParried(isParried: true);
    }

    // The owner's recovery (vanilla Alive) without its life rewrite: back to idle, the AI resumes.
    void IEnemyParryPresentation.EndParryMirror(bool restore)
    {
        ViciousDasherBehaviour behaviour = _dasher == null ? null : _dasher.ViciousDasherBehaviour;
        if (!restore || behaviour == null || !behaviour.GotParry) return;
        behaviour.GotParry = false;
        if (_dasher.AnimatorInjector != null) _dasher.AnimatorInjector.IsParried(isParried: false);
    }

    // What ViciousDasher.Damage does to a parried dasher: the stagger ends with the one-second pause.
    bool IEnemyParryPresentation.ApplyParriedHit()
    {
        ViciousDasherBehaviour behaviour = _dasher.ViciousDasherBehaviour;
        if (behaviour != null)
        {
            behaviour.GotParry = false;
            behaviour.ResetParryRecover();
        }
        if (_dasher.AnimatorInjector != null) _dasher.AnimatorInjector.IsParried(isParried: false);
        return true;
    }

    // Own riposte: BeginLocalRecover already started the local pause (from the Damage hook); own
    // recovery: Alive already played Idle. The authority's hit: take its current state now.
    void IEnemyParryPresentation.OnOwnedParryEnded(bool byAuthority)
    {
        if (!byAuthority) return;
        _localRecoverUntil = 0f;
        _appliedState = PresentationUnknown;
        if (_latestState != PresentationUnknown) ApplySpecialState(_latestState, null);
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
/// Vanilla parry recovery (the Parry state's ParryBehaviour → Behaviour.Alive) on a follower: it
/// runs only for this client's own stagger (the core suppresses it otherwise), and its life rewrite
/// (half of base) is undone, since the life is the authority's.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ViciousDasherBehaviour), nameof(ViciousDasherBehaviour.Alive))]
internal static class ViciousDasherAlivePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(ViciousDasherBehaviour __instance, out float __state)
    {
        ViciousDasherEnemySyncHandler handler = ViciousDasherEnemySyncHandler.FindFollowerHandler(__instance);
        __state = handler != null && handler.Enemy != null ? handler.Enemy.CurrentLife : -1f;
    }

    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ViciousDasherBehaviour __instance, float __state)
    {
        if (__state < 0f || __instance == null) return;
        ViciousDasherEnemy dasher = __instance.GetComponentInParent<ViciousDasherEnemy>();
        if (dasher != null) dasher.CurrentLife = __state;
    }
}
