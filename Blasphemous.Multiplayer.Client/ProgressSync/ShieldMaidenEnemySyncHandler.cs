using System.Collections.Generic;
using HarmonyLib;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.ShieldMaiden;
using Gameplay.GameControllers.Enemies.ShieldMaiden.Animator;
using Gameplay.GameControllers.Enemies.ShieldMaiden.IA;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the shield maiden (<see cref="ShieldMaiden"/>, prefab ShieldMaiden / EN24).
///
/// The scene authority runs the vanilla tree (ShieldMaiden.asset: wander, chase the target it sees,
/// attack in range). Its behaviour has its own Update, which starts the tree once in range (Awaken)
/// and ticks the parry recovery, so followers turn the component off. Followers walk/stop and face
/// from snapshots, replay each attack from the EnemyAttack packet (the clip's AttackAnimationEvent
/// hits the follower's local Penitent), flash on hits and play the vanilla death.
///
/// The front guard is driven by the animator (an animation event raises the shield, the attack
/// state lowers it), so a follower playing the same clips guards like the authority's copy; a hit
/// resolves on the attacker's copy, as for the walking tomb.
///
/// Parry: on the shared two-way parry core (<see cref="EnemyParrySync"/>; this class is its
/// <see cref="IEnemyParryPresentation"/>). Vanilla OnParry sets PARRY and a private timer
/// (_parryTime = maxParryTime, 0.6 s in the prefab) that blocks attacks; only the timer ends the
/// stagger (CheckParryCounter → ParryRecover), a hit does not. On a follower the behaviour is off,
/// so the handler runs that timer for its own player's parry. The host mirrors a guest's parry with
/// PARRY and the timer, and <see cref="ShieldMaidenParryCounterPatch"/> holds the timer's end while
/// mirroring. A parry on the authority's copy reaches followers as SpecialState 1 (PARRY held).
///
/// The tree caches GetTarget once for Chase(Vector3); <see cref="EnemyLiveChaseTargetPatch"/> makes
/// it follow the committed player. CanSeePenitent uses the vision cone, which sees puppets.
/// Followers skip the push-apart lerp between overlapping enemies (it would fight the snapshot
/// position; the authority's copy already separates). Online, execution is disabled until the
/// execution chain is synced.
/// </summary>
public sealed class ShieldMaidenEnemySyncHandler : EnemySyncHandler, IEnemyParryPresentation
{
    private const byte PresentationNormal = 0;
    private const byte PresentationParried = 1;

    private static readonly int ParryHash = Animator.StringToHash("PARRY");

    // Instance ids of follower copies, read by the per-frame overlap guard.
    private static readonly HashSet<int> FollowerIds = new HashSet<int>();

    private ShieldMaiden _maiden;
    private ShieldMaidenBehaviour _behaviour;
    private int _maidenId;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;
    private byte _appliedState = PresentationNormal;
    private float _localParryRemaining;
    private EnemyParrySync _parry;

    // ShieldMaidenBehaviour private state: the parry timer and the attack cooldown.
    private static readonly AccessTools.FieldRef<ShieldMaidenBehaviour, float> ParryTimeRef =
        AccessTools.FieldRefAccess<ShieldMaidenBehaviour, float>("_parryTime");
    private static readonly AccessTools.FieldRef<ShieldMaidenBehaviour, float> AttackLapseRef =
        AccessTools.FieldRefAccess<ShieldMaidenBehaviour, float>("_currentAttackLapse");

    protected override void OnAttach()
    {
        _maiden = Enemy as ShieldMaiden;
        if (_maiden == null) return;
        _parry ??= new EnemyParrySync(_maiden, this);
        _maidenId = _maiden.GetInstanceID();
        _behaviour = _maiden.Behaviour != null ? _maiden.Behaviour : _maiden.GetComponent<ShieldMaidenBehaviour>();
    }

    internal static bool IsFollowerCopy(ShieldMaiden maiden) =>
        FollowerIds.Count > 0 && maiden != null && FollowerIds.Contains(maiden.GetInstanceID());

    internal override bool IsWalking => _maiden != null && _maiden.Input != null && Mathf.Abs(_maiden.Input.HorizontalInput) > 0.01f;
    // No hurt animation, only a flash, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;

    private bool IsDead => _maiden == null || _maiden.Status.Dead;

    internal override EnemyParrySync ParrySync => _parry;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _maiden == null ? null : _maiden.Animator;
            return animator != null && animator.GetBool(ParryHash) ? PresentationParried : PresentationNormal;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_maiden == null || _behaviour == null) return;
        _parry.SetAuthority(authority);
        _isAuthority = authority;
        _localParryRemaining = 0f;

        if (authority)
        {
            FollowerIds.Remove(_maidenId);
        }
        else
        {
            FollowerIds.Add(_maidenId);
            _appliedState = PresentationNormal;
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            // A parry held by this copy as authority would never be released by the new one.
            if (_maiden.AnimatorInyector != null) _maiden.AnimatorInyector.ParryRecover();
            if (Core.Logic.Penitent != null) _maiden.Target = Core.Logic.Penitent.gameObject;
        }
        _behaviour.enabled = authority;

        // A maiden that woke earlier and was a follower in between would otherwise stay stopped.
        if (authority && _behaviour.Awaken && !IsDead) _behaviour.StartBehaviour();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_maiden != null && target != null) _maiden.Target = target;
    }

    internal override void OnSyncUpdate()
    {
        _parry?.Tick();
        // Follower parry recovery (vanilla ShieldMaidenBehaviour.CheckParryCounter). Its end is this
        // player's recovery even while the host mirrors it as SpecialState 1: the core reports it.
        if (_localParryRemaining <= 0f) return;
        _localParryRemaining -= Time.deltaTime;
        if (_localParryRemaining > 0f) return;
        _localParryRemaining = 0f;
        if (_isAuthority || IsDead || _maiden.AnimatorInyector == null) return;
        _maiden.AnimatorInyector.ParryRecover();
    }

    /// <summary>A local player parried this follower copy; vanilla OnParry already set PARRY.</summary>
    internal void NoteLocalParry()
    {
        if (_isAuthority || _behaviour == null || IsDead) return;
        _localParryRemaining = Mathf.Max(_behaviour.maxParryTime, 0.01f);
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_maiden == null || IsDead) return;
        _maiden.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
        if (_maiden.AnimatorInyector == null) return;
        if (walking) _maiden.AnimatorInyector.Walk();
        else _maiden.AnimatorInyector.Stop();
    }

    // Vanilla LookAtTarget turns instantly (orientation and sprite), there is no turn clip.
    private void Face(EntityOrientation orientation)
    {
        if (_maiden.Status.Orientation != orientation) _maiden.SetOrientation(orientation);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || _maiden.AnimatorInyector == null || state == _appliedState) return;
        _appliedState = state;
        if (state == PresentationParried) _maiden.AnimatorInyector.Parry();
        else if (_localParryRemaining <= 0f) _maiden.AnimatorInyector.ParryRecover();
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_maiden == null || _maiden.AnimatorInyector == null || IsDead) return false;

        // Still staggered by a parry: ATTACK would wait in the trigger and fire late.
        Animator animator = _maiden.Animator;
        if (animator != null && animator.GetBool(ParryHash)) return false;

        Face((EntityOrientation)orientation);
        _replayingRemoteAttack = true;
        try
        {
            _maiden.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_maiden == null || IsDead) return;
        _parry.OnRemoteHit();
        if (_maiden.ColorFlash != null) _maiden.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_maiden == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        _parry.OnAuthoritativeHit();
        if (_maiden.ColorFlash != null) _maiden.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla ShieldMaiden.Damage on death: damage area off, then Behaviour.Death() (stop moving,
        // stop the tree, DEATH). DEATH can restart its own clip, so it is played once. The death
        // clip's exit destroys the maiden.
        if (_maiden == null || _behaviour == null || _deathPlayed) return;
        _deathPlayed = true;
        _localParryRemaining = 0f;
        _parry.OnDeath();
        if (_maiden.DamageArea != null && _maiden.DamageArea.DamageAreaCollider != null)
            _maiden.DamageArea.DamageAreaCollider.enabled = false;
        _behaviour.Death();
    }

    private void OnDestroy()
    {
        FollowerIds.Remove(_maidenId);
    }

    // ---- Parry presentation (EnemyParrySync) ---------------------------------------------------

    bool IEnemyParryPresentation.IsParried
    {
        get
        {
            Animator animator = _maiden == null ? null : _maiden.Animator;
            return animator != null && animator.GetBool(ParryHash);
        }
    }

    // What vanilla OnParry does, without calling it (no camera shake: that is the parrier's).
    void IEnemyParryPresentation.BeginParryMirror()
    {
        if (_behaviour == null || _maiden.AnimatorInyector == null) return;
        AttackLapseRef(_behaviour) = Random.Range(-0.3f, 0f);
        _maiden.AnimatorInyector.Parry();
        ParryTimeRef(_behaviour) = Mathf.Max(_behaviour.maxParryTime, 0.01f);
    }

    // Restore: vanilla CheckParryCounter's recovery (PARRY off, cooldown reset), run by the behaviour
    // on its next update from a just-expired timer. Otherwise the timer simply runs on.
    void IEnemyParryPresentation.EndParryMirror(bool restore)
    {
        if (!restore || _behaviour == null || IsDead) return;
        ParryTimeRef(_behaviour) = -0.001f;
    }

    // Vanilla ShieldMaiden.Damage leaves PARRY on: only the timer ends the stagger.
    bool IEnemyParryPresentation.ApplyParriedHit() => false;

    // Only reached through a hit that ends the stagger, which this enemy has none of; kept safe.
    void IEnemyParryPresentation.OnOwnedParryEnded(bool byAuthority)
    {
        if (!byAuthority) return;
        _localParryRemaining = 0f;
        if (_appliedState != PresentationParried && _maiden.AnimatorInyector != null) _maiden.AnimatorInyector.ParryRecover();
    }

    // Host mirroring a guest's parry: the timer must not finish the recovery.
    internal bool HoldParryRecovery => _isAuthority && _parry != null && _parry.SuppressNativeRecovery;
}

/// <summary>
/// Host mirroring a guest's parry: vanilla CheckParryCounter would end it after maxParryTime. The
/// timer is kept just above zero (attacks stay blocked) until the mirror ends.
/// </summary>
[HarmonyPatch(typeof(ShieldMaidenBehaviour), "CheckParryCounter")]
internal static class ShieldMaidenParryCounterPatch
{
    private static readonly AccessTools.FieldRef<ShieldMaidenBehaviour, float> ParryTimeRef =
        AccessTools.FieldRefAccess<ShieldMaidenBehaviour, float>("_parryTime");

    [HarmonyPrefix]
    private static bool Prefix(ShieldMaidenBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null) return true;
        ShieldMaidenEnemySyncHandler handler = __instance.GetComponent<ShieldMaidenEnemySyncHandler>();
        if (handler == null || !handler.HoldParryRecovery) return true;
        ref float timer = ref ParryTimeRef(__instance);
        timer = Mathf.Max(timer - Time.deltaTime, 0.001f);
        return false;
    }
}

/// <summary>Authority: forwards each native attack to followers as an EnemyAttack packet.</summary>
[HarmonyLib.HarmonyPatch(typeof(ShieldMaidenAnimatorInyector), nameof(ShieldMaidenAnimatorInyector.Attack))]
internal static class ShieldMaidenAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ShieldMaidenAnimatorInyector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

/// <summary>A follower copy parried by its local player recovers on the handler's timer.</summary>
[HarmonyLib.HarmonyPatch(typeof(ShieldMaidenBehaviour), nameof(ShieldMaidenBehaviour.OnParry))]
internal static class ShieldMaidenFollowerParryPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ShieldMaidenBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null) return;
        ShieldMaidenEnemySyncHandler handler = __instance.GetComponent<ShieldMaidenEnemySyncHandler>();
        if (handler != null) handler.NoteLocalParry();
    }
}

/// <summary>
/// Followers skip vanilla's push-apart between overlapping enemies (LateUpdate, MotionLerper): it
/// moves the transform and would fight the snapshot position, which already carries the authority's
/// separation.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ShieldMaiden), nameof(ShieldMaiden.CheckOverlappingEnemies))]
internal static class ShieldMaidenFollowerOverlapPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(ShieldMaiden __instance) => !ShieldMaidenEnemySyncHandler.IsFollowerCopy(__instance);
}
