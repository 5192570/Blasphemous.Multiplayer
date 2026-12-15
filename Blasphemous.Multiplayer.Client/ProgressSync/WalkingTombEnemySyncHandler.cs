using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.WalkingTomb;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the WalkingTomb class (spawn target walkingtomb).
///
/// The WalkingTomb has no behaviour tree. Its StateMachine runs two states: Walk (patrol forward,
/// turn at walls and ledges) and Attack (entered when Enemy.Target is in front, in the vision cone
/// and within MinAttackDistance; the animator's ATTACK bool is held while that stays true).
/// Enemy.Target is the committed nearest player and <see cref="VisionConeRemotePlayerPatch"/> lets
/// the cone see puppets, so remote players trigger attacks on the authority without new patches.
///
/// Followers disable the behaviour and the state machine, take position and facing from
/// snapshots, and mirror the authority's ATTACK bool, carried as SpecialState. The follower's own
/// attack clip then fires AnimationEvent_Attack, whose weapon hits the follower's local Penitent.
///
/// The guard (the prefab guards its back: GuardSide.Back, vanilla GuardHit) is resolved on the
/// attacker's own copy (facing from snapshots, attacker = local Penitent), and a guarded hit changes no life, so it is not reported. That copy must guard like
/// the authority's: vanilla only sets IsGuarding in the behaviour's OnStart, so OnAttach sets it.
/// Online, execution is disabled until the execution chain is synced.
/// </summary>
public sealed class WalkingTombEnemySyncHandler : EnemySyncHandler
{
    private const byte PresentationWalk = 0;
    private const byte PresentationAttack = 1;

    private WalkingTomb _tomb;
    private bool _isAuthority = true;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _tomb = Enemy as WalkingTomb;
        // Vanilla sets this in WalkingTombBehaviour.OnStart, which a follower never runs (its
        // behaviour stays disabled), and Enemy.IsHitGuarded requires it. Without it a follower
        // copy took hits on its guarded back too: the remote player could damage it from any side.
        if (_tomb != null) _tomb.IsGuarding = true;
    }

    // Walking is the animator's default loop; there is no walk parameter to mirror.
    internal override bool IsWalking => false;
    // No hurt animation, only a flash, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    private bool IsDead => _tomb == null || _tomb.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _tomb == null ? null : _tomb.Animator;
            return animator != null && animator.GetBool("ATTACK") ? PresentationAttack : PresentationWalk;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_tomb == null) return;
        _isAuthority = authority;
        if (!authority)
        {
            StopMovement();
            if (Core.Logic.Penitent != null) _tomb.Target = Core.Logic.Penitent.gameObject;
        }
        EnforceRole();
    }

    /// <summary>
    /// The behaviour drives nothing by itself here (its states call it), but WalkingTomb.OnPlayerSpawn
    /// re-enables it; the state machine is what runs Walk/Attack. Both belong to the authority only.
    /// </summary>
    internal void EnforceRole()
    {
        if (_tomb == null) return;
        bool run = _isAuthority && !IsDead;
        if (_tomb.Behaviour != null) _tomb.Behaviour.enabled = run;
        if (_tomb.StateMachine != null) _tomb.StateMachine.enabled = run;
    }

    // WalkingTombBehaviour.StopMovement reads a field set only in its OnStart, so a follower whose
    // behaviour never started would throw; do the same two writes directly.
    private void StopMovement()
    {
        if (_tomb.Inputs != null) _tomb.Inputs.HorizontalInput = 0f;
        if (_tomb.Controller != null && _tomb.Controller.PlatformCharacterPhysics != null)
            _tomb.Controller.PlatformCharacterPhysics.HSpeed = 0f;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_tomb != null && target != null) _tomb.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_tomb == null || IsDead) return;
        _tomb.entityCurrentState = (EntityStates)state;
        _tomb.SetOrientation((EntityOrientation)orientation);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _tomb == null || IsDead || _tomb.AnimatorInjector == null) return;
        _tomb.AnimatorInjector.Attack(state == PresentationAttack);
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_tomb == null || IsDead || _tomb.ColorFlash == null) return;
        _tomb.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_tomb == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_tomb.ColorFlash != null) _tomb.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla WalkingTomb.Damage plays DEATH when the hit kills; OnDeath (behaviour) disables the
        // state machine and stops movement. A copy killed by a sync message runs neither, and a second
        // DEATH trigger would restart the clip, so play it once.
        if (_tomb == null) return;
        StopMovement();
        if (_tomb.StateMachine != null) _tomb.StateMachine.enabled = false;
        if (_deathPlayed || _tomb.AnimatorInjector == null) return;
        _deathPlayed = true;
        _tomb.AnimatorInjector.Attack(false);
        _tomb.AnimatorInjector.Death();
    }

    /// <summary>Vanilla Damage already played DEATH on a local killing hit.</summary>
    internal void NoteNativeDeath() => _deathPlayed = true;
}

/// <summary>WalkingTomb.OnPlayerSpawn re-enables the behaviour; keep a follower's AI dormant.</summary>
[HarmonyLib.HarmonyPatch(typeof(WalkingTomb), "OnPlayerSpawn")]
internal static class WalkingTombPlayerSpawnRolePatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(WalkingTomb __instance)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return;
        WalkingTombEnemySyncHandler handler = __instance.GetComponent<WalkingTombEnemySyncHandler>();
        if (handler != null) handler.EnforceRole();
    }
}

/// <summary>A local killing hit runs vanilla Damage, which plays DEATH itself.</summary>
[HarmonyLib.HarmonyPatch(typeof(WalkingTomb), nameof(WalkingTomb.Damage), new[] { typeof(Hit) })]
internal static class WalkingTombNativeDeathPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(WalkingTomb __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        WalkingTombEnemySyncHandler handler = __instance.GetComponent<WalkingTombEnemySyncHandler>();
        if (handler != null) handler.NoteNativeDeath();
    }
}
