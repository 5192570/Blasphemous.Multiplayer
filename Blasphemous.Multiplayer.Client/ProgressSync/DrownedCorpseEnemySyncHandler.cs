using Blasphemous.Multiplayer.Client.Network;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Entities;
using Gameplay.GameControllers.Entities.StateMachine;
using UnityEngine;
using DrownedCorpseEnemy = Gameplay.GameControllers.Enemies.DrownedCorpse.DrownedCorpse;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the drowned corpse (<see cref="DrownedCorpseEnemy"/>, EN203). It cannot die:
/// DrownedCorpse.Damage never touches life, it only makes the corpse sink.
///
/// Vanilla: DrownedCorpseBehaviour.OnUpdate sleeps (hidden) for 8–16 s, then wakes when a target is
/// in sight (vision cone, within ActivationDistance and 2 units of height), charges in a straight
/// line, and sinks again when it loses the target, hits a wall or a ledge, or is hit. Its animator
/// is driven by two bools and a trigger: VANISH (false = Default → Awake → Idle), RUN (Idle →
/// ReadyToRun → Run), DAMAGE (any state → Damage); clip events toggle its damage area and helmet,
/// and the run clip's attack hurts the local Penitent.
///
/// Online, the authority runs the behaviour against EnemySync's committed target (vision sees
/// puppets, VisionConeRemotePlayerPatch). Followers turn off the behaviour, the state machine and
/// the controller, take position and facing from snapshots and copy VANISH and RUN from SpecialState
/// (bits 0 and 1); bit 2 means the authority's animator is in Damage, which raises DAMAGE and the
/// flash once on the follower; bit 3 is Behaviour.IsChasing (set by the chase state once it runs).
/// The clips then play as on the authority, events included. DrownedCorpseAttack only hits while
/// IsChasing, so the follower holds the authority's value and its copy hurts its own Penitent.
///
/// A guest's hit runs vanilla on the guest (sink) and is reported through the combat-state path
/// (state 1 here means "sunk by a hit", not a parry); the host makes its copy sink the same way.
/// Until the host's state shows the sink, the guest keeps its own (at most HitHoldSeconds).
/// Not synced: the helmet each copy picks at random (cosmetic).
/// </summary>
public sealed class DrownedCorpseEnemySyncHandler : EnemySyncHandler
{
    private const byte BitVanish = 1;
    private const byte BitRun = 2;
    private const byte BitDamage = 4;
    private const byte BitChasing = 8;
    private const float MovingSpeed = 0.5f;
    private static readonly int RunStateHash = Animator.StringToHash("Run");
    private const float HitHoldSeconds = 1.5f;
    private static readonly int VanishParam = Animator.StringToHash("VANISH");
    private static readonly int RunParam = Animator.StringToHash("RUN");
    private static readonly int DamageTrigger = Animator.StringToHash("DAMAGE");
    private static readonly int DamageStateHash = Animator.StringToHash("Damage");

    private DrownedCorpseEnemy _corpse;
    private bool _isAuthority = true;
    private bool _stateMachineEnabled;
    private bool _lastDamageBit;
    private float _localHitHoldUntil;
    // [CorpseDiag] change tracking.
    private byte _diagState = byte.MaxValue;
    private bool _diagMoving;
    private bool _diagInRun;
    private float _diagLastX;

    protected override void OnAttach()
    {
        _corpse = Enemy as DrownedCorpseEnemy;
        if (_corpse == null) return;
        StateMachine machine = _corpse.GetComponent<StateMachine>();
        if (machine != null) _stateMachineEnabled = machine.enabled;
    }

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => false;
    internal override bool SupportsCombatStateSync => true;
    internal bool IsFollowerCopy => !_isAuthority;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _corpse == null ? null : _corpse.Animator;
            if (animator == null) return BitVanish;
            byte state = 0;
            if (animator.GetBool(VanishParam)) state |= BitVanish;
            if (animator.GetBool(RunParam)) state |= BitRun;
            if (animator.GetCurrentAnimatorStateInfo(0).shortNameHash == DamageStateHash) state |= BitDamage;
            if (_corpse.Behaviour != null && _corpse.Behaviour.IsChasing) state |= BitChasing;
            return state;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_corpse == null) return;
        _isAuthority = authority;
        if (_corpse.Behaviour != null) _corpse.Behaviour.enabled = authority;
        StateMachine machine = _corpse.GetComponent<StateMachine>();
        if (machine != null) machine.enabled = authority && _stateMachineEnabled;
        if (_corpse.Controller != null) _corpse.Controller.enabled = authority;
        if (authority) return;

        _lastDamageBit = false;
        if (_corpse.Input != null) _corpse.Input.HorizontalInput = 0f;
        if (Core.Logic.Penitent != null) _corpse.Target = Core.Logic.Penitent.gameObject;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_corpse != null && target != null) _corpse.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_corpse == null) return;
        _corpse.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_corpse.Status.Orientation == facing) return;
        _corpse.SetOrientation(facing);
        // Vanilla LookAtTarget also mirrors the damage area (SetColliderScale).
        if (_corpse.EntityDamageArea != null && _corpse.EntityDamageArea.DamageAreaCollider != null)
            _corpse.EntityDamageArea.DamageAreaCollider.transform.localScale = new Vector3(facing == EntityOrientation.Right ? 1f : -1f, 1f, 1f);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _corpse == null) return;
        Animator animator = _corpse.Animator;
        if (animator == null) return;
        bool vanish = (state & BitVanish) != 0;
        bool damage = (state & BitDamage) != 0;

        // The guest's own hit sank its copy: keep that until the host's copy has sunk too.
        if (Time.unscaledTime < _localHitHoldUntil)
        {
            if (!vanish) return;
            _localHitHoldUntil = 0f;
        }

        animator.SetBool(VanishParam, vanish);
        animator.SetBool(RunParam, (state & BitRun) != 0);
        _corpse.IsChasing = (state & BitChasing) != 0;
        if (damage && !_lastDamageBit && animator.GetCurrentAnimatorStateInfo(0).shortNameHash != DamageStateHash)
        {
            animator.SetTrigger(DamageTrigger);
            if (_corpse.ColorFlash != null) _corpse.ColorFlash.TriggerColorFlash();
        }
        _lastDamageBit = damage;
    }

    // Guest, after vanilla Damage sank its copy: the host sinks its copy too.
    internal void OnLocalHit()
    {
        if (_isAuthority || _corpse == null || !EnemySyncManager.IsConnected) return;
        _localHitHoldUntil = Time.unscaledTime + HitHoldSeconds;
        EnemyDeathSyncManager.ReportCombatStateChange(_corpse, CombatStateParried, "drowned corpse hit");
    }

    // Host: a guest hit the corpse. Vanilla Behaviour.Damage (back to sleep, DAMAGE, VANISH) and the
    // flash, unless it is already sinking.
    internal override void ApplyRemoteCombatState(byte state, byte orientation, string ownerName)
    {
        if (!_isAuthority || state != CombatStateParried || _corpse == null || _corpse.Behaviour == null) return;
        Animator animator = _corpse.Animator;
        if (animator != null && animator.GetBool(VanishParam)) return;
        _corpse.Behaviour.Damage();
        if (_corpse.ColorFlash != null) _corpse.ColorFlash.TriggerColorFlash();
    }

    internal override void OnSyncUpdate()
    {
        if (!EnemyDiagnostics.EnableDrownedCorpseDiagnostics || _corpse == null || !EnemySyncManager.IsConnected) return;
        Animator animator = _corpse.Animator;
        if (animator == null) return;
        string role = _isAuthority ? "authority" : "follower";
        float x = _corpse.transform.position.x;
        float speed = Time.deltaTime > 0f ? Mathf.Abs(x - _diagLastX) / Time.deltaTime : 0f;
        _diagLastX = x;

        byte state = SpecialState;
        if (state != _diagState)
        {
            SharedDiagnosticLogger.Info($"[CorpseDiag] {role} state {_diagState}->{state} x={x:0.00}");
            _diagState = state;
        }
        bool inRun = animator.GetCurrentAnimatorStateInfo(0).shortNameHash == RunStateHash;
        if (inRun != _diagInRun)
        {
            SharedDiagnosticLogger.Info($"[CorpseDiag] {role} animator {(inRun ? "entered" : "left")} Run x={x:0.00}");
            _diagInRun = inRun;
        }
        bool moving = speed > MovingSpeed;
        if (moving != _diagMoving)
        {
            SharedDiagnosticLogger.Info($"[CorpseDiag] {role} {(moving ? "started" : "stopped")} moving x={x:0.00} speed={speed:0.00}");
            _diagMoving = moving;
        }
    }

    // It never loses life, so there are no damage reports, hit cues or deaths to apply.
    internal override void ApplyRemoteHit(byte orientation) { }
    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation) { }
    internal override void ApplyDeath() { }
}

/// <summary>Guest: a hit sank the local copy; tell the host.</summary>
[HarmonyLib.HarmonyPatch(typeof(DrownedCorpseEnemy), nameof(DrownedCorpseEnemy.Damage))]
internal static class DrownedCorpseHitSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(DrownedCorpseEnemy __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null) return;
        DrownedCorpseEnemySyncHandler handler = __instance.GetComponent<DrownedCorpseEnemySyncHandler>();
        if (handler != null && handler.IsFollowerCopy) handler.OnLocalHit();
    }
}
