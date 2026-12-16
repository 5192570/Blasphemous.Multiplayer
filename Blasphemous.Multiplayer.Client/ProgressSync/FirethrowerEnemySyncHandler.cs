using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Firethrower;
using Gameplay.GameControllers.Enemies.Firethrower.Attack;
using Gameplay.GameControllers.Enemies.Firethrower.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the firethrower (<see cref="Firethrower"/>, prefab Firethrower / EN21).
///
/// The scene authority runs the vanilla tree (Firethrower.asset): while free to move, chase a
/// visible target and attack within MinAttackDistance once the visual sensor sees a player
/// (IsPlayerSeen, driven from puppets too by <see cref="EnemyRemotePerception"/>), else wander.
/// The attack is timed by the behaviour's own Update: CHARGE, then the ATTACK bool for
/// attackDuration, then the AttackEnd clip. Its fire colliders are switched by the clips'
/// animation events and burn whoever stays in them.
///
/// Followers turn the behaviour component off (its Update starts the tree once in range and runs
/// the attack timers) and mirror the attack as SpecialState: 1 charging (CHARGE), 2 throwing
/// (ATTACK held). Their own clips then switch their own fire colliders, which burn the follower's
/// local Penitent. They walk/stop and turn from snapshots (vanilla turn: facing without sprite
/// flip + TURN, the clip's exit flips it) and also flip the clips' visual placeholders, which
/// vanilla flips only while chasing or wandering. Hits blink (no hurt animation, not executable).
///
/// The tree caches GetTarget for Chase(Vector3) (<see cref="EnemyLiveChaseTargetPatch"/>).
/// The attack timers are private, so a copy promoted back to authority clears them (reflection)
/// rather than resume a half-run attack against an animator that has moved on.
/// </summary>
public sealed class FirethrowerEnemySyncHandler : EnemySyncHandler
{
    private const byte PresentationIdle = 0;
    private const byte PresentationCharging = 1;
    private const byte PresentationThrowing = 2;

    private static readonly int AttackHash = Animator.StringToHash("ATTACK");

    private static readonly FieldInfo ChargeTimeField = AccessTools.Field(typeof(FirethrowerBehaviour), "currentChargeTime");
    private static readonly FieldInfo AttackTimeField = AccessTools.Field(typeof(FirethrowerBehaviour), "currentAttackTime");

    private readonly EnemyRemotePerception _perception = new EnemyRemotePerception();
    private Firethrower _firethrower;
    private FirethrowerBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private byte _appliedState = PresentationIdle;

    protected override void OnAttach()
    {
        _firethrower = Enemy as Firethrower;
        if (_firethrower == null) return;
        _behaviour = _firethrower.Behaviour != null ? _firethrower.Behaviour : _firethrower.GetComponent<FirethrowerBehaviour>();
    }

    internal override bool IsWalking => _firethrower != null && _firethrower.Input != null && Mathf.Abs(_firethrower.Input.HorizontalInput) > 0.01f;
    // No hurt animation, only a blink, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;

    private bool IsDead => _firethrower == null || _firethrower.Status.Dead;

    private FirethrowerAttack FireAttack
    {
        get
        {
            if (_firethrower == null) return null;
            if (_firethrower.AnimatorInyector != null && _firethrower.AnimatorInyector.attack != null)
                return _firethrower.AnimatorInyector.attack;
            return _firethrower.Attack as FirethrowerAttack;
        }
    }

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _firethrower == null ? null : _firethrower.Animator;
            if (animator == null) return PresentationIdle;
            if (animator.GetBool(AttackHash)) return PresentationThrowing;
            return IsInChargeState(animator) ? PresentationCharging : PresentationIdle;
        }
    }

    private static bool IsInChargeState(Animator animator)
    {
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        return info.IsName("Charge") || info.IsName("CHARGELOOP");
    }

    internal override void OnSyncUpdate()
    {
        // Authority, online: the attack needs IsPlayerSeen(), which vanilla sets only from the local
        // Penitent's collider; puppets in the visual sensor count too.
        if (!_isAuthority || _behaviour == null || IsDead || !EnemySyncManager.IsConnected) return;
        _perception.DrivePerception(_behaviour, out bool _, out bool _, out bool _);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_firethrower == null || _behaviour == null) return;
        _isAuthority = authority;
        Animator animator = _firethrower.Animator;

        if (authority)
        {
            ClearAttackCycle(animator);
        }
        else
        {
            _perception.ClearMirrors();
            _appliedState = PresentationIdle;
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (_firethrower.AnimatorInyector != null) _firethrower.AnimatorInyector.StopAttack();
            // CHARGELOOP only leaves on ATTACK; the new authority's next attack arrives as state 1 or 2.
            if (animator != null && IsInChargeState(animator)) animator.Play("Idle");
            if (Core.Logic.Penitent != null) _firethrower.Target = Core.Logic.Penitent.gameObject;
        }
        // The behaviour's own Update starts the tree once in range (Awaken) and runs the attack timers.
        _behaviour.enabled = authority;

        // A firethrower that woke earlier and was a follower in between would otherwise stay stopped.
        if (authority && _behaviour.Awaken && !IsDead) _behaviour.StartBehaviour();
    }

    // A promoted copy must not resume attack timers frozen when it was demoted, nor wait for an
    // AttackEnd its animator already played: IsFreeToMove() would stay false and freeze the tree.
    private void ClearAttackCycle(Animator animator)
    {
        if (ChargeTimeField != null) ChargeTimeField.SetValue(_behaviour, -1f);
        if (AttackTimeField != null) AttackTimeField.SetValue(_behaviour, -1f);
        if (_behaviour.Firethrower != null) _behaviour.OnAttackAnimationFinished();
        if (_firethrower.AnimatorInyector != null) _firethrower.AnimatorInyector.StopAttack();
        if (animator != null && IsInChargeState(animator)) animator.Play("Idle");
    }

    internal override void SetTarget(GameObject target)
    {
        if (_firethrower != null && target != null) _firethrower.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_firethrower == null || IsDead) return;
        _firethrower.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
        if (_firethrower.AnimatorInyector == null) return;
        if (walking) _firethrower.AnimatorInyector.Walk();
        else _firethrower.AnimatorInyector.Stop();
    }

    private void Face(EntityOrientation orientation)
    {
        if (_behaviour == null) return;
        // Wait for a running turn clip; its exit flips the sprite to the facing it started with.
        if (_firethrower.Status.Orientation != orientation && !_behaviour.TurningAround)
        {
            // Vanilla turn: facing without sprite flip and the TURN clip, whose exit flips it.
            Vector3 side = orientation == EntityOrientation.Left ? Vector3.left : Vector3.right;
            _behaviour.LookAtTarget(_firethrower.transform.position + side);
        }

        // Vanilla ChangePlaceholderDirection, which runs only in Chase/Wander.
        Transform placeholders = _behaviour.attackPlaceholderParent;
        float direction = _firethrower.Status.Orientation == EntityOrientation.Left ? -1f : 1f;
        if (placeholders != null && placeholders.localScale.x != direction)
            placeholders.localScale = new Vector3(direction, 1f, 1f);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || _firethrower.AnimatorInyector == null || state == _appliedState) return;
        byte previous = _appliedState;
        _appliedState = state;

        switch (state)
        {
            case PresentationCharging:
                _firethrower.AnimatorInyector.Charge();
                break;
            case PresentationThrowing:
                // A missed charge (late join, dropped snapshots): play it, ATTACK then continues it.
                if (previous != PresentationCharging) _firethrower.AnimatorInyector.Charge();
                _firethrower.AnimatorInyector.Attack();
                break;
            default:
                _firethrower.AnimatorInyector.StopAttack();
                // A charge that ended without fire (authority change) would otherwise loop forever.
                Animator animator = _firethrower.Animator;
                if (previous == PresentationCharging && animator != null && IsInChargeState(animator)) animator.Play("Idle");
                break;
        }
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_firethrower == null || IsDead || _firethrower.DamageEffect == null) return;
        _firethrower.DamageEffect.Blink(0f, 0.05f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_firethrower == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_firethrower.DamageEffect != null) _firethrower.DamageEffect.Blink(0f, 0.05f);
    }

    internal override void ApplyDeath()
    {
        // Vanilla Firethrower.Damage on death: damage area off, then Behaviour.Death() (stop, tree off,
        // DEATH); OnDeath turns the attack colliders off. OnDeath is subscribed in the behaviour's
        // OnStart, which a follower may never run, so the colliders are turned off here too. The
        // death clip's Dispose event deactivates the firethrower.
        if (_firethrower == null || _behaviour == null || _deathPlayed) return;
        _deathPlayed = true;

        FirethrowerAttack attack = FireAttack;
        if (attack != null)
        {
            attack.SetFireLevel(FirethrowerAttack.FIRE_LEVEL.NONE);
            foreach (BoxCollider2D attackCollider in attack.GetComponentsInChildren<BoxCollider2D>())
                attackCollider.enabled = false;
        }
        if (_firethrower.DamageArea != null && _firethrower.DamageArea.DamageAreaCollider != null)
            _firethrower.DamageArea.DamageAreaCollider.enabled = false;
        _behaviour.Death();
    }
}

/// <summary>
/// Vanilla <c>FirethrowerBehaviour.Wander</c> and <c>Idle</c> start with
/// <c>Debug.Log("Firethrower: WANDER")</c> / <c>Debug.Log("Firethrower: IDLE")</c>, and the
/// behaviour tree calls them every frame while the firethrower wanders or stands, offline too.
/// Unity logs carry a stack trace, so a line per frame costs real time on a slow machine (online it
/// lands in the host's log, which runs the tree). This removes only those calls: the string load
/// and the <c>Debug.Log</c> become no-ops, the rest of each method is untouched. If a game update
/// changes a method, nothing matches and it stays vanilla.
/// </summary>
internal static class FirethrowerLogSilencer
{
    private static readonly MethodInfo DebugLog = AccessTools.Method(typeof(Debug), nameof(Debug.Log), new[] { typeof(object) });

    internal static IEnumerable<CodeInstruction> RemoveLog(IEnumerable<CodeInstruction> instructions, string message)
    {
        List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
        for (int i = 0; i + 1 < codes.Count; i++)
        {
            if (codes[i].opcode != OpCodes.Ldstr || !(codes[i].operand is string text) || text != message || !codes[i + 1].Calls(DebugLog))
                continue;
            // Nop keeps any labels and exception blocks attached to these instructions.
            codes[i].opcode = OpCodes.Nop;
            codes[i].operand = null;
            codes[i + 1].opcode = OpCodes.Nop;
            codes[i + 1].operand = null;
            break;
        }
        return codes;
    }
}

[HarmonyPatch(typeof(FirethrowerBehaviour), nameof(FirethrowerBehaviour.Wander))]
internal static class FirethrowerWanderLogPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        FirethrowerLogSilencer.RemoveLog(instructions, "Firethrower: WANDER");
}

[HarmonyPatch(typeof(FirethrowerBehaviour), nameof(FirethrowerBehaviour.Idle))]
internal static class FirethrowerIdleLogPatch
{
    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        FirethrowerLogSilencer.RemoveLog(instructions, "Firethrower: IDLE");
}
