using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.CowardTrapper.AI;
using Gameplay.GameControllers.Enemies.CowardTrapper.Attack;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using CowardTrapperEnemy = Gameplay.GameControllers.Enemies.CowardTrapper.CowardTrapper;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the coward trapper (<see cref="CowardTrapperEnemy"/>, EN29).
///
/// Vanilla: CowardTrapperBehaviour.OnUpdate (re-enabled every frame by CowardTrapper.OnUpdate once
/// it has a target) raises RUN (Scared clip) when a seen target comes within ActivationDistance; the
/// clip's event calls AnimatorInjector.Run, which starts a run-away coroutine away from the target
/// and sets RUNNING. While running it drops a trap every SpawningTrapInterval (at most 3 alive, not
/// on one-way platforms). A trap (CowardTrap) hurts a collider tagged Penitent once and breaks;
/// any hit breaks it too; it breaks itself after 4 s.
///
/// Online, the authority runs that against EnemySync's committed target (vision sees puppets,
/// VisionConeRemotePlayerPatch). Followers skip the behaviour update and the run coroutine, turn the
/// controller off, take position and facing from snapshots and play the authority's animator state
/// (Idle, Scared, Run) from SpecialState. Each trap is relayed (EnemyAttack): a follower drops its
/// own trap where its copy stands, which only hurts its local Penitent. Breaking a trap is local to
/// the screen it was broken on. Hits play HURT and flash; death plays DEATH, whose clip event
/// deactivates the object.
/// </summary>
public sealed class CowardTrapperEnemySyncHandler : EnemySyncHandler
{
    private static readonly string[] PhaseStates = { "Idle", "Scared", "Run" };
    private const byte PhaseIdle = 0;
    private const byte PhaseRun = 2;
    private static readonly int[] PhaseHashes =
    {
        Animator.StringToHash("Idle"), Animator.StringToHash("Scared"), Animator.StringToHash("Run"),
    };
    private static readonly int HurtStateHash = Animator.StringToHash("Hurt");
    private static readonly int DeathStateHash = Animator.StringToHash("Death");

    private CowardTrapperEnemy _trapper;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;
    private byte _appliedPhase = byte.MaxValue;
    // The prefab's StateMachine setting, restored if a follower copy becomes the authority.
    private bool _stateMachineEnabled;

    protected override void OnAttach()
    {
        _trapper = Enemy as CowardTrapperEnemy;
        if (_trapper != null && _trapper.StateMachine != null) _stateMachineEnabled = _trapper.StateMachine.enabled;
    }

    internal override bool IsWalking => false;
    // HURT is a trigger, not EntityStates.Hurt, so hits are broadcast from the damage itself.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _trapper == null || _trapper.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _trapper == null ? null : _trapper.Animator;
            if (animator == null) return PhaseIdle;
            int hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            for (byte phase = 0; phase < PhaseHashes.Length; phase++)
                if (PhaseHashes[phase] == hash) return phase;
            // Hurt keeps the phase it interrupted: RUNNING tells which one it returns to.
            return animator.GetBool("RUNNING") ? PhaseRun : PhaseIdle;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_trapper == null) return;
        _isAuthority = authority;
        if (_trapper.Controller != null) _trapper.Controller.enabled = authority && !IsDead;
        if (_trapper.StateMachine != null) _trapper.StateMachine.enabled = authority && _stateMachineEnabled && !IsDead;
        if (authority) return;

        _appliedPhase = byte.MaxValue;
        if (_trapper.Behaviour != null) _trapper.Behaviour.StopAllCoroutines();
        if (_trapper.Input != null) _trapper.Input.HorizontalInput = 0f;
        if (Core.Logic.Penitent != null) _trapper.Target = Core.Logic.Penitent.gameObject;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_trapper != null && target != null) _trapper.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_trapper == null || IsDead) return;
        _trapper.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        // Vanilla RunAway sets the facing and flipX by hand; SetOrientation does both.
        if (_trapper.Status.Orientation != facing || _trapper.SpriteRenderer.flipX != (facing == EntityOrientation.Left))
            _trapper.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _trapper == null || IsDead || state >= PhaseStates.Length || state == _appliedPhase) return;
        _appliedPhase = state;
        Animator animator = _trapper.Animator;
        if (animator == null) return;
        animator.SetBool("RUNNING", state == PhaseRun);
        animator.ResetTrigger("RUN");
        int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        // A hurt clip plays out (it leaves by RUNNING), and death is final.
        if (current == PhaseHashes[state] || current == HurtStateHash || current == DeathStateHash) return;
        animator.Play(PhaseStates[state]);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_trapper == null || IsDead || _trapper.Attack == null || _trapper.Behaviour == null) return false;
        _replayingRemoteAttack = true;
        try
        {
            // Vanilla SpawnTraps: a trap at the trapper's feet, owned by it.
            GameObject trapObject = _trapper.Attack.SummonAreaOnPoint(_trapper.transform.position);
            CowardTrap trap = trapObject == null ? null : trapObject.GetComponent<CowardTrap>();
            if (trap == null) return false;
            trap.SetOwner(_trapper);
            _trapper.Behaviour.AddTrap(trap);
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation) => PlayHit();

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_trapper == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        PlayHit();
    }

    // Vanilla CowardTrapper.Damage without the life change.
    private void PlayHit()
    {
        if (_trapper == null || IsDead || _trapper.AnimatorInjector == null) return;
        _trapper.AnimatorInjector.Hurt();
        if (_trapper.ColorFlash != null) _trapper.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla CowardTrapper.Damage on death: DEATH and the damage area off. The clip's event
        // deactivates the object.
        if (_trapper == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_trapper.Behaviour != null) _trapper.Behaviour.StopAllCoroutines();
        if (_trapper.Input != null) _trapper.Input.HorizontalInput = 0f;
        if (_trapper.DamageArea != null && _trapper.DamageArea.DamageAreaCollider != null)
            _trapper.DamageArea.DamageAreaCollider.enabled = false;
        if (_trapper.AnimatorInjector != null) _trapper.AnimatorInjector.Death();
    }

    internal static CowardTrapperEnemySyncHandler Find(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        CowardTrapperEnemy trapper = component.GetComponentInParent<CowardTrapperEnemy>();
        return trapper == null ? null : trapper.GetComponent<CowardTrapperEnemySyncHandler>();
    }
}

/// <summary>Followers: no scare check and no trap drops of their own (CowardTrapper.OnUpdate re-enables the behaviour every frame).</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrapperBehaviour), nameof(CowardTrapperBehaviour.OnUpdate))]
internal static class CowardTrapperFollowerUpdatePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(CowardTrapperBehaviour __instance)
    {
        CowardTrapperEnemySyncHandler handler = CowardTrapperEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>Followers: the Scared clip's event must not start a run of their own (position comes from snapshots).</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrapperBehaviour), nameof(CowardTrapperBehaviour.StartRun))]
internal static class CowardTrapperFollowerRunPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(CowardTrapperBehaviour __instance)
    {
        CowardTrapperEnemySyncHandler handler = CowardTrapperEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>Authority: relays each dropped trap to followers.</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrapperBehaviour), nameof(CowardTrapperBehaviour.AddTrap))]
internal static class CowardTrapperTrapSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(CowardTrapperBehaviour __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}
