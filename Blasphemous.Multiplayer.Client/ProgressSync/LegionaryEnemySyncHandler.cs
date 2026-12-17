using System.Reflection;
using Blasphemous.Multiplayer.Client.Network;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Legionary.AI;
using Gameplay.GameControllers.Enemies.Legionary.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using LegionaryEnemy = Gameplay.GameControllers.Enemies.Legionary.Legionary;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the legionary (<see cref="LegionaryEnemy"/>, EN34, both prefabs; spawn
/// target legionary).
///
/// Vanilla: a code StateMachine. Wander walks and turns at walls/ledges until the vision cone sees
/// Enemy.Target, then Attack chases it (RUN) and, within MinDistanceAttack, raises a random
/// LIGHT_ATTACK or SPIN_ATTACK. It only takes damage while CanTakeDamage, which the attack clips
/// open and close (OpenToAttacks/CloseAttackWindow) and a parry opens; the clips also raise its
/// shield (IsGuarding), lunge it forward with the MotionLerper and switch the weapons' damage.
/// A hit plays HURT; the MaxHitsWhileHurt-th hit closes it and raises SUMMON_ATTACK (Taunt clip),
/// whose TauntImpact event calls lightning down on Enemy.Target. Only the light attack can be
/// parried (Parry: PARRY, GotParry, open to the riposte); the Parry state recovers on its own after
/// 0.75 s (ParryBehaviour → Behaviour.Alive). A guarded spin pushes it back 1 unit. Death: DEATH,
/// whose clip event deactivates it. No execution prefab.
///
/// Online, the authority runs that against EnemySync's committed target (puppets through
/// VisionConeRemotePlayerPatch). Followers turn the state machine and the controller off, follow
/// snapshots, and replay the authority's animator state from SpecialState: low nibble the phase
/// (Idle/Walk/Run as the WALK/RUN bools; LightAttack, SpinAttack, Hurt, Taunt, Parry, Death played
/// directly), bits 4-6 a counter of action-state entries so a repeated attack replays too. The
/// clips then run on the follower with their events: its weapons hurt its local Penitent, its
/// attack windows and shield decide whether its player's hits land, and its lightning strikes the
/// nearest player (the authority's target as seen there). The clips' lunges are skipped on
/// followers (position comes from snapshots). A follower's own hit plays Hurt at once; the hurt
/// count and the summon are the authority's (from the damage report).
///
/// Parry is two-way (the vicious dasher's scheme, PARRY_EXECUTION_SYNC_PLAN.md step 1): the player
/// who parries owns the episode on their copy (vanilla) and a follower owner reports parried, then
/// normal when its riposte or the recovery ends it. The host mirrors it without native calls:
/// GotParry (the AI holds), the Parry state, open to hits; the mirror's own recovery is suppressed
/// and ends on the owner's report, a hit, the owner leaving, or authority loss. A parry seen in
/// the authority's phase also opens a follower copy to its player's hits until the phase ends.
/// Not mirrored: the push-back when a guest guards the spin (that copy only).
/// </summary>
public sealed class LegionaryEnemySyncHandler : EnemySyncHandler
{
    private const byte PhaseIdle = 0;
    private const byte PhaseWalk = 1;
    private const byte PhaseRun = 2;
    private const byte PhaseLightAttack = 3;
    private const byte PhaseSpinAttack = 4;
    private const byte PhaseHurt = 5;
    private const byte PhaseTaunt = 6;
    private const byte PhaseParry = 7;
    private const byte PhaseDeath = 8;
    private const byte PhaseUnknown = 0x0F;
    private const int UnappliedKey = -1;

    private static readonly string[] PhaseStates =
        { "Idle", "Walk", "Run", "LightAttack", "SpinAttack", "Hurt", "Taunt", "Parry", "Death" };
    private static readonly int[] PhaseHashes = BuildHashes();

    private static readonly int WalkParam = Animator.StringToHash("WALK");
    private static readonly int RunParam = Animator.StringToHash("RUN");
    private static readonly int HurtParam = Animator.StringToHash("HURT");
    private static readonly int SummonParam = Animator.StringToHash("SUMMON_ATTACK");
    private static readonly int[] TriggerParams =
    {
        HurtParam, SummonParam, Animator.StringToHash("PARRY"),
        Animator.StringToHash("LIGHT_ATTACK"), Animator.StringToHash("SPIN_ATTACK")
    };

    // LegionaryBehaviour.Legionary has a protected setter, set by OnStart, which a behaviour the
    // follower never enabled may not run; its methods need it on followers.
    private static readonly MethodInfo BehaviourLegionarySetter =
        AccessTools.PropertySetter(typeof(LegionaryBehaviour), "Legionary");

    private const float MirrorOwnerCheckInterval = 0.5f;
    private const float MirrorTimeout = 3f;
    private const float LocalHurtEcho = 0.5f;

    private LegionaryEnemy _legionary;
    private LegionaryBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;

    // Authority: action-state entry counter.
    private int _lastStateHash;
    private float _lastNormalizedTime;
    private byte _actionCounter;

    // Follower: last applied (phase, counter) and the latest received.
    private int _appliedKey = UnappliedKey;
    private int _latestKey = UnappliedKey;
    private byte _appliedPhase = PhaseUnknown;
    private bool _openedByRemoteParry;
    private float _localHurtAt = float.NegativeInfinity;

    // Two-way parry.
    private bool _ownsLocalParry;
    private string _mirroredParryOwner;
    private float _mirrorStartedAt;
    private float _nextMirrorOwnerCheck;
    private bool _mirrorOpenedDamage;

    private static int[] BuildHashes()
    {
        var hashes = new int[PhaseStates.Length];
        for (int i = 0; i < hashes.Length; i++) hashes[i] = Animator.StringToHash(PhaseStates[i]);
        return hashes;
    }

    protected override void OnAttach()
    {
        _legionary = Enemy as LegionaryEnemy;
        if (_legionary == null) return;
        _behaviour = _legionary.Behaviour != null ? _legionary.Behaviour : _legionary.GetComponentInChildren<LegionaryBehaviour>();
        EnsureBehaviourLegionary();
    }

    private void EnsureBehaviourLegionary()
    {
        if (_behaviour == null || BehaviourLegionarySetter == null) return;
        if (Traverse.Create(_behaviour).Property("Legionary").GetValue() == null)
            BehaviourLegionarySetter.Invoke(_behaviour, new object[] { _legionary });
    }

    internal override bool IsWalking => false;
    // The hit cue only flashes; the hurt animation comes from SpecialState.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;
    internal bool IsFollowerCopy => !_isAuthority;
    private bool IsDead => _legionary == null || _legionary.Status.Dead;
    private Animator Anim => _legionary == null ? null : _legionary.Animator;

    internal override byte SpecialState
    {
        get
        {
            byte phase = CurrentPhase();
            return (byte)(phase | ((_actionCounter & 7) << 4));
        }
    }

    private byte CurrentPhase()
    {
        Animator animator = Anim;
        if (animator == null) return PhaseUnknown;
        int hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        for (byte i = 0; i < PhaseHashes.Length; i++)
            if (PhaseHashes[i] == hash) return i;
        return PhaseUnknown;
    }

    private static bool IsActionPhase(byte phase) => phase >= PhaseLightAttack && phase <= PhaseParry;

    internal override void OnSyncUpdate()
    {
        if (_legionary == null || IsDead) return;
        if (_isAuthority)
        {
            TrackActionEntries();
            if (_mirroredParryOwner != null) TickParryMirror();
            return;
        }
        if (_legionary.StateMachine != null && _legionary.StateMachine.enabled) _legionary.StateMachine.enabled = false;
    }

    // Counts entries into action states (and restarts of one, e.g. Hurt replayed on a second hit).
    private void TrackActionEntries()
    {
        Animator animator = Anim;
        if (animator == null) return;
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        int hash = info.shortNameHash;
        float time = info.normalizedTime;
        bool entered = hash != _lastStateHash || time < _lastNormalizedTime - 0.2f;
        _lastStateHash = hash;
        _lastNormalizedTime = time;
        if (!entered) return;
        byte phase = CurrentPhase();
        if (IsActionPhase(phase)) _actionCounter = (byte)((_actionCounter + 1) & 7);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_legionary == null) return;
        EnsureBehaviourLegionary();
        if (!authority) EndParryMirror("this copy is no longer the authority", restore: true);
        else _ownsLocalParry = false;
        _isAuthority = authority;
        _appliedKey = UnappliedKey;
        _appliedPhase = PhaseUnknown;
        _openedByRemoteParry = false;
        _lastStateHash = 0;

        bool run = authority && !IsDead;
        if (_legionary.Controller != null) _legionary.Controller.enabled = run;
        // Behaviour.OnStart (any role) put the state machine in Wander; a promoted copy resumes from it.
        if (_legionary.StateMachine != null) _legionary.StateMachine.enabled = run;
        if (authority) return;

        if (_legionary.MotionLerper != null && _legionary.MotionLerper.IsLerping) _legionary.MotionLerper.StopLerping();
        if (_legionary.Inputs != null) _legionary.Inputs.HorizontalInput = 0f;
        if (Core.Logic.Penitent != null) _legionary.Target = Core.Logic.Penitent.gameObject;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_legionary != null && target != null) _legionary.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_legionary == null || IsDead) return;
        _legionary.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_legionary.Status.Orientation != facing) _legionary.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _legionary == null || IsDead) return;
        byte phase = (byte)(state & 0x0F);
        if (phase == PhaseUnknown || phase >= PhaseStates.Length) return;
        int key = state & 0x7F;
        _latestKey = key;
        if (phase == PhaseDeath)
        {
            ApplyDeath();
            return;
        }
        // This client's player owns a parry on this copy: it plays out locally (vanilla).
        if (_behaviour != null && _behaviour.GotParry) return;
        if (key == _appliedKey) return;
        _appliedKey = key;

        Animator animator = Anim;
        if (animator == null) return;
        byte previous = _appliedPhase;
        _appliedPhase = phase;

        // A parry by the authority's player opened the copies; its end closes this one again.
        if (_openedByRemoteParry && phase != PhaseParry)
        {
            _openedByRemoteParry = false;
            _legionary.CanTakeDamage = false;
        }

        if (!IsActionPhase(phase))
        {
            animator.SetBool(WalkParam, phase == PhaseWalk);
            animator.SetBool(RunParam, phase == PhaseRun);
            return;
        }

        // This player's own hit already played Hurt here; the authority's echo of it is late.
        if (phase == PhaseHurt && previous != PhaseHurt && Time.time - _localHurtAt < LocalHurtEcho) return;

        animator.SetBool(WalkParam, false);
        animator.SetBool(RunParam, false);
        foreach (int trigger in TriggerParams) animator.ResetTrigger(trigger);
        animator.Play(PhaseHashes[phase], 0, 0f);
        if (phase == PhaseParry)
        {
            _openedByRemoteParry = true;
            _legionary.CanTakeDamage = true;
        }
    }

    // Followers: vanilla Behaviour.Damage counts hits and may summon; that is the authority's call.
    // This player's hit still shows at once.
    internal bool HandleFollowerLocalDamage()
    {
        if (_isAuthority) return false;
        Animator animator = Anim;
        if (animator == null || IsDead) return true;
        byte phase = CurrentPhase();
        if (phase == PhaseLightAttack || phase == PhaseSpinAttack || phase == PhaseParry || phase == PhaseHurt)
        {
            animator.ResetTrigger(HurtParam);
            animator.Play(PhaseHashes[PhaseHurt], 0, 0f);
            _localHurtAt = Time.time;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_legionary == null || IsDead || _legionary.ColorFlash == null) return;
        _legionary.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_legionary == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_legionary.ColorFlash != null) _legionary.ColorFlash.TriggerColorFlash();
        if (_behaviour == null) return;

        // What Legionary.Damage does to a parried legionary: the riposte closes it again.
        if (_behaviour.GotParry)
        {
            EndParryMirror("riposte", restore: false);
            _behaviour.GotParry = false;
            _legionary.CanTakeDamage = false;
        }
        _behaviour.Damage();
        SettleReactionTriggers();
    }

    // Behaviour.Damage raises HURT or SUMMON_ATTACK, which only some states take. A remote hit can
    // land in a state vanilla never takes a hit in; a trigger left pending would fire much later.
    private void SettleReactionTriggers()
    {
        Animator animator = Anim;
        if (animator == null) return;
        byte phase = CurrentPhase();
        if (animator.GetBool(SummonParam) && phase != PhaseIdle && phase != PhaseHurt)
        {
            animator.ResetTrigger(SummonParam);
            animator.ResetTrigger(HurtParam);
            animator.Play(PhaseHashes[PhaseTaunt], 0, 0f);
            return;
        }
        if (animator.GetBool(HurtParam) &&
            phase != PhaseLightAttack && phase != PhaseSpinAttack && phase != PhaseParry && phase != PhaseHurt)
        {
            animator.ResetTrigger(HurtParam);
            if (phase != PhaseTaunt) animator.Play(PhaseHashes[PhaseHurt], 0, 0f);
        }
    }

    internal override void ApplyDeath()
    {
        if (_legionary == null || _deathPlayed) return;
        _deathPlayed = true;
        EndParryMirror("enemy died", restore: false);
        if (_legionary.StateMachine != null) _legionary.StateMachine.enabled = false;
        if (_legionary.MotionLerper != null && _legionary.MotionLerper.IsLerping) _legionary.MotionLerper.StopLerping();
        if (_legionary.Inputs != null) _legionary.Inputs.HorizontalInput = 0f;
        if (_legionary.AnimatorInjector != null) _legionary.AnimatorInjector.Death();
    }

    // ---- Two-way parry -------------------------------------------------------------------------

    internal override bool SupportsCombatStateSync => true;
    internal override byte CombatState =>
        _mirroredParryOwner != null || (_behaviour != null && _behaviour.GotParry) ? CombatStateParried : CombatStateNormal;

    // While mirroring a guest's parry, the Parry state's own timer must not end it: only the owner does.
    internal bool SuppressNativeParryRecovery => _isAuthority && _mirroredParryOwner != null;

    internal override void ApplyRemoteCombatState(byte state, byte orientation, string ownerName)
    {
        if (!_isAuthority || IsDead || _behaviour == null || string.IsNullOrEmpty(ownerName)) return;
        if (state == CombatStateNormal)
        {
            if (_mirroredParryOwner == ownerName) EndParryMirror("owner recovered", restore: true);
            return;
        }
        if (state != CombatStateParried) return;
        if (_mirroredParryOwner != null)
        {
            _mirroredParryOwner = ownerName;
            return;
        }
        // The host's own player parried it natively: that episode is the host's.
        if (_behaviour.GotParry) return;
        BeginParryMirror(ownerName);
    }

    private void BeginParryMirror(string ownerName)
    {
        _mirroredParryOwner = ownerName;
        _mirrorStartedAt = Time.unscaledTime;
        _nextMirrorOwnerCheck = Time.unscaledTime + MirrorOwnerCheckInterval;
        // What vanilla Parry() does, without calling it: stop the lunge, hold the AI, stagger, open.
        if (_legionary.MotionLerper != null && _legionary.MotionLerper.IsLerping) _legionary.MotionLerper.StopLerping();
        _behaviour.GotParry = true;
        _mirrorOpenedDamage = !_legionary.CanTakeDamage;
        _legionary.CanTakeDamage = true;
        _legionary.IsGuarding = false;
        Animator animator = Anim;
        if (animator != null)
        {
            foreach (int trigger in TriggerParams) animator.ResetTrigger(trigger);
            animator.Play(PhaseHashes[PhaseParry], 0, 0f);
        }
        LogParry(ownerName, "mirrors parry (presentation only)");
    }

    private void EndParryMirror(string reason, bool restore)
    {
        if (_mirroredParryOwner == null) return;
        string owner = _mirroredParryOwner;
        _mirroredParryOwner = null;
        if (restore && !IsDead && _behaviour != null && _behaviour.GotParry)
        {
            // The owner's recovery (vanilla Alive): back to idle, the AI resumes.
            _behaviour.GotParry = false;
            if (_mirrorOpenedDamage) _legionary.CanTakeDamage = false;
            Animator animator = Anim;
            if (animator != null && CurrentPhase() == PhaseParry) animator.Play(PhaseHashes[PhaseIdle], 0, 0f);
        }
        _mirrorOpenedDamage = false;
        LogParry(owner, $"parry mirror ended: {reason}");
    }

    private void TickParryMirror()
    {
        if (_behaviour == null || !_behaviour.GotParry)
        {
            // The host's own hit ended it the vanilla way (Legionary.Damage).
            EndParryMirror("stagger ended by a hit", restore: false);
            return;
        }
        if (Time.unscaledTime - _mirrorStartedAt > MirrorTimeout)
        {
            EndParryMirror("no recovery report", restore: true);
            return;
        }
        if (Time.unscaledTime < _nextMirrorOwnerCheck) return;
        _nextMirrorOwnerCheck = Time.unscaledTime + MirrorOwnerCheckInterval;
        if (!IsPlayerConnected(_mirroredParryOwner)) EndParryMirror("owner left the session", restore: true);
    }

    /// <summary>Vanilla Legionary.Parry ran on this copy: this client's player parried it.</summary>
    internal void OnNativeParry()
    {
        if (_legionary == null || IsDead) return;
        if (_isAuthority)
        {
            if (_mirroredParryOwner != null) EndParryMirror("host parried natively", restore: false);
            return;
        }
        _ownsLocalParry = true;
        EnemyDeathSyncManager.ReportCombatStateChange(_legionary, CombatStateParried, "parry");
    }

    /// <summary>Follower: this client's parry ended (riposte hit or the 0.75 s recovery).</summary>
    internal void EndLocalParryOwnership(string source)
    {
        if (!_ownsLocalParry) return;
        _ownsLocalParry = false;
        // Take the authority's state from the next change on, not the one held during the parry.
        _appliedKey = _latestKey;
        if (!IsDead) EnemyDeathSyncManager.ReportCombatStateChange(_legionary, CombatStateNormal, source);
    }

    private void LogParry(string owner, string what) =>
        SharedDiagnosticLogger.Info($"[CombatStateSync] Legionary host {what}, owner={owner}, life={(_legionary != null ? _legionary.CurrentLife : -1f):0.###}");

    // ---- Lookup --------------------------------------------------------------------------------

    internal static LegionaryEnemySyncHandler Find(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        LegionaryEnemy legionary = component.GetComponentInParent<LegionaryEnemy>();
        return legionary == null ? null : legionary.GetComponent<LegionaryEnemySyncHandler>();
    }

    internal static LegionaryEnemySyncHandler FindFollower(Component component)
    {
        LegionaryEnemySyncHandler handler = Find(component);
        return handler != null && handler.IsFollowerCopy ? handler : null;
    }
}

/// <summary>This client's player parried the legionary (owner side of the two-way parry).</summary>
[HarmonyPatch(typeof(LegionaryEnemy), nameof(LegionaryEnemy.Parry))]
internal static class LegionaryParryReportPatch
{
    [HarmonyPostfix]
    private static void Postfix(LegionaryEnemy __instance)
    {
        LegionaryEnemySyncHandler handler = LegionaryEnemySyncHandler.Find(__instance);
        if (handler != null) handler.OnNativeParry();
    }
}

/// <summary>Follower owner: the riposte (a hit while parried) ends the local parry.</summary>
[HarmonyPatch(typeof(LegionaryEnemy), nameof(LegionaryEnemy.Damage), new[] { typeof(Hit) })]
internal static class LegionaryRiposteEndPatch
{
    [HarmonyPrefix]
    private static void Prefix(LegionaryEnemy __instance, out bool __state) =>
        __state = __instance != null && __instance.Behaviour != null && __instance.Behaviour.GotParry;

    [HarmonyPostfix]
    private static void Postfix(LegionaryEnemy __instance, bool __state)
    {
        if (!__state || __instance.Behaviour.GotParry) return;
        LegionaryEnemySyncHandler handler = LegionaryEnemySyncHandler.FindFollower(__instance);
        if (handler != null) handler.EndLocalParryOwnership("riposte");
    }
}

/// <summary>
/// Vanilla parry recovery (Parry state's ParryBehaviour → Behaviour.Alive): skipped on the host while
/// mirroring a guest's parry; on a follower it runs and the owner reports its recovery.
/// </summary>
[HarmonyPatch(typeof(LegionaryBehaviour), nameof(LegionaryBehaviour.Alive))]
internal static class LegionaryAlivePatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryBehaviour __instance)
    {
        LegionaryEnemySyncHandler handler = LegionaryEnemySyncHandler.Find(__instance);
        return handler == null || !handler.SuppressNativeParryRecovery;
    }

    [HarmonyPostfix]
    private static void Postfix(LegionaryBehaviour __instance)
    {
        LegionaryEnemySyncHandler handler = LegionaryEnemySyncHandler.FindFollower(__instance);
        if (handler != null) handler.EndLocalParryOwnership("alive");
    }
}

/// <summary>Followers: the hurt count and the summon are the authority's; the local hit shows Hurt.</summary>
[HarmonyPatch(typeof(LegionaryBehaviour), nameof(LegionaryBehaviour.Damage))]
internal static class LegionaryFollowerDamagePatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryBehaviour __instance)
    {
        LegionaryEnemySyncHandler handler = LegionaryEnemySyncHandler.FindFollower(__instance);
        return handler == null || !handler.HandleFollowerLocalDamage();
    }
}

/// <summary>Followers: lightning strikes the nearest player (the authority's likely target) as seen here.</summary>
[HarmonyPatch(typeof(LegionaryBehaviour), nameof(LegionaryBehaviour.LightningSummonAttack))]
internal static class LegionaryFollowerLightningPatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryBehaviour __instance)
    {
        LegionaryEnemySyncHandler handler = LegionaryEnemySyncHandler.FindFollower(__instance);
        if (handler == null) return true;
        LegionaryEnemy legionary = __instance.GetComponentInParent<LegionaryEnemy>();
        if (legionary == null || legionary.LightningSummonAttack == null) return false;
        GameObject target = EnemyPlayerTargets.NearestPreferringFacing(legionary.transform.position, legionary.Status.Orientation);
        if (target != null) legionary.LightningSummonAttack.SummonAreaOnPoint(target.transform.position);
        return false;
    }
}

/// <summary>Followers: the clips' lunges would fight the position snapshots.</summary>
[HarmonyPatch(typeof(LegionaryAnimator), nameof(LegionaryAnimator.AnimationEvent_AttackDisplacement))]
internal static class LegionaryFollowerAttackLungePatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryAnimator __instance) => LegionaryEnemySyncHandler.FindFollower(__instance) == null;
}

[HarmonyPatch(typeof(LegionaryAnimator), nameof(LegionaryAnimator.AnimationEvent_SpinAttackDisplacement))]
internal static class LegionaryFollowerSpinLungePatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryAnimator __instance) => LegionaryEnemySyncHandler.FindFollower(__instance) == null;
}

/// <summary>Followers: the guarded-spin push-back (a lerp) stays off the follower copy.</summary>
[HarmonyPatch(typeof(LegionaryEnemy), "OnAttackGuarded")]
internal static class LegionaryFollowerGuardedPushPatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryEnemy __instance) => LegionaryEnemySyncHandler.FindFollower(__instance) == null;
}

/// <summary>Followers: facing comes from snapshots (the attack clips' exit turns to the local Penitent).</summary>
[HarmonyPatch(typeof(LegionaryBehaviour), nameof(LegionaryBehaviour.LookAtTarget))]
internal static class LegionaryFollowerLookAtPatch
{
    [HarmonyPrefix]
    private static bool Prefix(LegionaryBehaviour __instance) => LegionaryEnemySyncHandler.FindFollower(__instance) == null;
}
