using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Runner;
using Gameplay.GameControllers.Enemies.Runner;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Runner class (spawn target runner).
///
/// The Runner has no behaviour tree. RunnerBehaviour.OnUpdate switches its StateMachine between
/// Idle and Chase when the VisionCone sees Enemy.Target (the committed nearest player; puppets via
/// <see cref="VisionConeRemotePlayerPatch"/>). Chase sets the RUN bool and heavy contact damage and
/// runs forward; a target behind it plays a turn-around (TURN_AROUND/TURNING, the facing flips
/// mid-clip), which ends in a scream 30% of the time. It hurts only by contact.
///
/// Followers disable the behaviour and the state machine and take position and facing from
/// snapshots. The authority's presentation rides SpecialState (idle, running, screaming, turning):
/// running sets RUN and heavy contact damage, so the follower's ContactDamage hits its local
/// Penitent as hard as the authority's copy would; a scream calls the vanilla Scream (which also
/// enters frenzy below half life, from the synced life); a turn plays the vanilla turn-around,
/// whose clip flips the facing itself, so snapshot facing waits until it ends. The turn-around's
/// random scream is skipped on followers: the authority's roll arrives as SpecialState.
///
/// RunnerBehaviour.Runner is set only in OnStart, and the scream and turn-around clip callbacks
/// use it, so the handler sets it for a follower whose behaviour never started.
/// Online, execution is disabled until the execution chain is synced.
/// </summary>
public sealed class RunnerEnemySyncHandler : EnemySyncHandler
{
    private const byte PresentationIdle = 0;
    private const byte PresentationRunning = 1;
    private const byte PresentationScreaming = 2;
    private const byte PresentationTurning = 3;

    private static readonly int RunHash = Animator.StringToHash("RUN");
    private static readonly int TurningHash = Animator.StringToHash("TURNING");

    private Runner _runner;
    private bool _isAuthority = true;
    private byte _appliedState = PresentationIdle;
    private bool _deathPlayed;

    // RunnerBehaviour.Runner has a private setter. Like the rest of the mod, non-public game members
    // go through reflection rather than relying on the runtime to skip access checks.
    private static readonly System.Reflection.MethodInfo BehaviourRunnerSetter =
        HarmonyLib.AccessTools.PropertySetter(typeof(Gameplay.GameControllers.Enemies.Runner.AI.RunnerBehaviour),
            nameof(Gameplay.GameControllers.Enemies.Runner.AI.RunnerBehaviour.Runner));

    protected override void OnAttach()
    {
        _runner = Enemy as Runner;
        if (_runner != null && _runner.Behaviour != null && _runner.Behaviour.Runner == null && BehaviourRunnerSetter != null)
            BehaviourRunnerSetter.Invoke(_runner.Behaviour, new object[] { _runner });
    }

    internal override bool IsWalking => false;
    // No hurt animation, only a flash, but followers still need the hit cue for it.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    private bool IsDead => _runner == null || _runner.Status.Dead;

    internal bool IsFollowerCopy => !_isAuthority;

    internal override byte SpecialState
    {
        get
        {
            if (_runner == null) return PresentationIdle;
            Animator animator = _runner.Animator;
            if (_runner.Behaviour != null && _runner.Behaviour.IsScreaming) return PresentationScreaming;
            if (animator == null) return PresentationIdle;
            if (animator.GetBool(TurningHash)) return PresentationTurning;
            return animator.GetBool(RunHash) ? PresentationRunning : PresentationIdle;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_runner == null) return;
        _isAuthority = authority;
        if (!authority)
        {
            _appliedState = PresentationIdle;
            StopMovement();
            SetContactDamage(heavy: false);
            if (_runner.AnimatorInjector != null) _runner.AnimatorInjector.Run(false);
            if (Core.Logic.Penitent != null) _runner.Target = Core.Logic.Penitent.gameObject;
        }
        bool run = authority && !IsDead;
        if (_runner.Behaviour != null) _runner.Behaviour.enabled = run;
        if (_runner.StateMachine != null) _runner.StateMachine.enabled = run;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_runner != null && target != null) _runner.Target = target;
    }

    // RunnerBehaviour.Stop without its Runner dependency.
    private void StopMovement()
    {
        if (_runner.Input != null) _runner.Input.HorizontalInput = 0f;
        if (_runner.Controller != null && _runner.Controller.PlatformCharacterPhysics != null)
            _runner.Controller.PlatformCharacterPhysics.HSpeed = 0f;
    }

    // Vanilla Chase/StopMovement: heavy contact damage at full strength while running, else normal.
    private void SetContactDamage(bool heavy)
    {
        if (_runner.Attack == null) return;
        _runner.Attack.SetContactDamageType(heavy ? DamageArea.DamageType.Heavy : DamageArea.DamageType.Normal);
        _runner.Attack.SetContactDamage(heavy ? _runner.Stats.Strength.Final : _runner.Attack.ContactDamageAmount);
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_runner == null || IsDead) return;
        _runner.entityCurrentState = (EntityStates)state;
        // The turn-around clip flips the facing at its midpoint and fixes the sprite on exit.
        Animator animator = _runner.Animator;
        if (animator != null && animator.GetBool(TurningHash)) return;
        _runner.SetOrientation((EntityOrientation)orientation);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _runner == null || IsDead || _runner.AnimatorInjector == null) return;
        if (state == _appliedState) return;
        _appliedState = state;

        bool running = state == PresentationRunning;
        _runner.AnimatorInjector.Run(running);
        SetContactDamage(running);

        if (state == PresentationScreaming && _runner.Behaviour != null)
            _runner.Behaviour.Scream();
        else if (state == PresentationTurning)
            _runner.AnimatorInjector.TurnAround();
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_runner == null || IsDead || _runner.ColorFlash == null) return;
        _runner.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_runner == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_runner.ColorFlash != null) _runner.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla Runner.Damage plays DEATH on the killing hit; the behaviour then idles. A copy
        // killed by a sync message gets neither, and a second DEATH trigger would restart the clip.
        if (_runner == null) return;
        StopMovement();
        if (_runner.StateMachine != null) _runner.StateMachine.enabled = false;
        if (_deathPlayed || _runner.AnimatorInjector == null) return;
        _deathPlayed = true;
        _runner.AnimatorInjector.Run(false);
        _runner.AnimatorInjector.Death();
    }

    /// <summary>Vanilla Damage already played DEATH on a local killing hit.</summary>
    internal void NoteNativeDeath() => _deathPlayed = true;
}

/// <summary>A local killing hit runs vanilla Damage, which plays DEATH itself.</summary>
[HarmonyLib.HarmonyPatch(typeof(Runner), nameof(Runner.Damage), new[] { typeof(Hit) })]
internal static class RunnerNativeDeathPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(Runner __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        RunnerEnemySyncHandler handler = __instance.GetComponent<RunnerEnemySyncHandler>();
        if (handler != null) handler.NoteNativeDeath();
    }
}

/// <summary>
/// The turn-around ends in a random scream. On a follower that would be a second, independent roll;
/// the authority's scream reaches followers as SpecialState instead.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(RunnerTurnAroundBehaviour), nameof(RunnerTurnAroundBehaviour.ThrowScream))]
internal static class RunnerFollowerTurnScreamPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(RunnerTurnAroundBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null || __instance.Runner == null) return true;
        RunnerEnemySyncHandler handler = __instance.Runner.GetComponent<RunnerEnemySyncHandler>();
        return handler == null || !handler.IsFollowerCopy;
    }
}
