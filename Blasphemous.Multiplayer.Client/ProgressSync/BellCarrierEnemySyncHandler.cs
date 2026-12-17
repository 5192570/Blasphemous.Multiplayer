using System.Collections.Generic;
using System.Reflection;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.BellCarrier;
using Gameplay.GameControllers.Enemies.BellCarrier.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using BellCarrierEnemy = Gameplay.GameControllers.Enemies.BellCarrier.BellCarrier;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the bell carrier (<see cref="BellCarrierEnemy"/>, EN03, spawn target bellcarrier).
///
/// Vanilla: a NodeCanvas tree (BellCarrier) wakes the carrier when CheckTrigger2D (TriggerStay, tag
/// Penitent) fires on its hearing or visual sensor, saving the touching object as the tree's
/// "Penitent". It then looks at that object and, while BellCarrierBehaviour.TargetInLine (a raycast
/// whose first hit within 15 units ahead must be tagged Penitent) holds, charges: the StartRun
/// state calls StartMovement, the Running state feeds the horizontal input each frame, and a wall
/// ahead plays WallCrash (a MotionLerper push). TurnAround's exit reverses the facing. Front hits
/// are guarded (sound only); back hits flash, set IsHurt and damage. Contact hurts only while the
/// animator is in Running (BellCarrierAttack, Penitent component required, so local only).
///
/// Online, the scene authority runs the tree. Puppets have no collider, so it registers both
/// sensors with <see cref="RemoteTriggerSensorBridge"/> (the CheckTrigger2D nodes then see puppets
/// and save the committed one), drives PlayerHeard/PlayerSeen with <see cref="EnemyRemotePerception"/>,
/// and <see cref="BellCarrierTargetInLinePatch"/> repeats the TargetInLine raycast for puppets.
///
/// Followers stop the tree and disable the behaviour component. BellCarrier.OnUpdate re-enables
/// the controller every frame, so it stays on with no input; the states that drive movement or
/// facing on their own (StartRun, Running, TurnAround exit, WallCrash, Idle's turn) are skipped on
/// followers, and position and facing come from snapshots. SpecialState carries the animator state
/// (low nibble), the CHASING bool, TargetInLine and the entity's IsChasing flag; followers play that
/// state when it changes and hold the bools so the controller does not leave it. IsChasing enables
/// the contact attack area, so a follower's Running copy hurts its own local Penitent. Hits flash.
/// Death: DEATH; the Death state destroys the object. Execution disabled online.
/// </summary>
public sealed class BellCarrierEnemySyncHandler : EnemySyncHandler
{
    private static readonly string[] PhaseStates =
    {
        "Idle", "StartRun", "Running", "StopRun", "TurnAround", "StartRunFromTurnAround", "WallCrash",
        "WallCrush", "BellHidden", "RisingBellToIdle", "IdleToHidden",
    };
    private const byte PhaseMask = 0x0F;
    private const byte PhaseUnknown = 0x0F;
    private const byte FlagChasingBool = 0x10;
    private const byte FlagTargetInLine = 0x20;
    private const byte FlagEntityChasing = 0x40;
    private static readonly int[] PhaseHashes = BuildHashes();
    private static readonly int DeathStateHash = Animator.StringToHash("Death");
    private static readonly int ChasingHash = Animator.StringToHash("CHASING");

    // TargetInLine has a private setter; followers hold the authority's value through it.
    private static readonly MethodInfo TargetInLineSetter =
        AccessTools.PropertySetter(typeof(BellCarrierBehaviour), nameof(BellCarrierBehaviour.TargetInLine));

    // Lookups from per-frame patches without a component search.
    private static readonly Dictionary<BellCarrierBehaviour, BellCarrierEnemySyncHandler> ByBehaviour =
        new Dictionary<BellCarrierBehaviour, BellCarrierEnemySyncHandler>();
    private static readonly Dictionary<Animator, BellCarrierEnemySyncHandler> FollowersByAnimator =
        new Dictionary<Animator, BellCarrierEnemySyncHandler>();

    private readonly EnemyRemotePerception _perception = new EnemyRemotePerception();
    private BellCarrierEnemy _carrier;
    private BellCarrierBehaviour _behaviour;
    private Collider2D _visualSensor;
    private Collider2D _hearingSensor;
    private bool _registeredSensors;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private byte _appliedPhase = byte.MaxValue;

    private static int[] BuildHashes()
    {
        int[] hashes = new int[PhaseStates.Length];
        for (int i = 0; i < hashes.Length; i++) hashes[i] = Animator.StringToHash(PhaseStates[i]);
        return hashes;
    }

    protected override void OnAttach()
    {
        _carrier = Enemy as BellCarrierEnemy;
        if (_carrier == null) return;
        _behaviour = _carrier.BellCarrierBehaviour != null
            ? _carrier.BellCarrierBehaviour
            : _carrier.GetComponent<BellCarrierBehaviour>();
        if (_behaviour != null) ByBehaviour[_behaviour] = this;
    }

    internal override bool IsWalking => false;
    // No hurt clip on a back hit, only a flash, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;
    internal override bool BlockFollowerBehaviourStart => true;

    internal bool IsFollowerCopy => !_isAuthority;
    internal bool IsOnlineAuthority => _isAuthority && EnemySyncManager.IsConnected;
    internal BellCarrierEnemy Carrier => _carrier;

    private bool IsDead => _carrier == null || _carrier.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _carrier == null ? null : _carrier.Animator;
            if (animator == null) return PhaseUnknown;
            byte phase = PhaseUnknown;
            int hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            for (byte i = 0; i < PhaseHashes.Length; i++)
            {
                if (PhaseHashes[i] != hash) continue;
                phase = i;
                break;
            }
            byte state = phase;
            if (animator.GetBool(ChasingHash)) state |= FlagChasingBool;
            if (_behaviour != null && _behaviour.TargetInLine) state |= FlagTargetInLine;
            if (_carrier.IsChasing) state |= FlagEntityChasing;
            return state;
        }
    }

    internal override void OnSyncUpdate()
    {
        if (!_registeredSensors && _behaviour != null) RegisterSensors();
        // Authority, online: puppets in the hearing/visual sensors count as heard/seen.
        if (!_isAuthority || _behaviour == null || IsDead || !EnemySyncManager.IsConnected) return;
        _perception.DrivePerception(_behaviour, out bool _, out bool _, out bool _);
    }

    private void RegisterSensors()
    {
        // Sensors resolve once; the bridge only answers while this copy is the authority.
        _registeredSensors = true;
        EnemySync sync = GetComponent<EnemySync>();
        if (sync == null) { _registeredSensors = false; return; }
        try { _visualSensor = _behaviour.GetVisualSensor(); } catch (System.Exception) { _visualSensor = null; }
        try { _hearingSensor = _behaviour.GetHearingSensor(); } catch (System.Exception) { _hearingSensor = null; }
        RemoteTriggerSensorBridge.Register(_visualSensor, sync);
        RemoteTriggerSensorBridge.Register(_hearingSensor, sync);
    }

    private void OnDestroy()
    {
        RemoteTriggerSensorBridge.Unregister(_visualSensor);
        RemoteTriggerSensorBridge.Unregister(_hearingSensor);
        if (_behaviour != null) ByBehaviour.Remove(_behaviour);
        if (_carrier != null && _carrier.Animator != null) FollowersByAnimator.Remove(_carrier.Animator);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_carrier == null || _behaviour == null) return;
        _isAuthority = authority;
        Animator animator = _carrier.Animator;

        if (!authority)
        {
            if (animator != null) FollowersByAnimator[animator] = this;
            _perception.ClearMirrors();
            _behaviour.StopBehaviour();
            _behaviour.StopAllCoroutines();
            _behaviour.enabled = false;
            _appliedPhase = byte.MaxValue;
            StopFollowerMotion();
            if (Core.Logic.Penitent != null) _carrier.Target = Core.Logic.Penitent.gameObject;
            return;
        }

        if (animator != null) FollowersByAnimator.Remove(animator);
        if (IsDead) return;
        _behaviour.enabled = true;
        // Vanilla starts the tree when the controller is enabled; a former follower restarts it here.
        if (_carrier.Controller != null && _carrier.Controller.enabled) _behaviour.StartBehaviour();
    }

    private void StopFollowerMotion()
    {
        if (_carrier.Inputs != null) _carrier.Inputs.HorizontalInput = 0f;
        if (_carrier.Controller == null) return;
        _carrier.Controller.MaxWalkingSpeed = 0f;
        if (_carrier.Controller.PlatformCharacterPhysics != null) _carrier.Controller.PlatformCharacterPhysics.HSpeed = 0f;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_carrier != null && target != null) _carrier.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_carrier == null || IsDead) return;
        _carrier.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_carrier.Status.Orientation != facing) _carrier.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _carrier == null || _behaviour == null || IsDead) return;
        bool targetInLine = (state & FlagTargetInLine) != 0;
        if (_behaviour.TargetInLine != targetInLine && TargetInLineSetter != null)
            TargetInLineSetter.Invoke(_behaviour, new object[] { targetInLine });
        // Enables the contact attack area (BellCarrierAttack.OnUpdate reads it).
        _carrier.IsChasing = (state & FlagEntityChasing) != 0;
        if (_carrier.Inputs != null) _carrier.Inputs.HorizontalInput = 0f;

        Animator animator = _carrier.Animator;
        if (animator == null) return;
        bool chasing = (state & FlagChasingBool) != 0;
        if (animator.GetBool(ChasingHash) != chasing) animator.SetBool(ChasingHash, chasing);

        byte phase = (byte)(state & PhaseMask);
        if (phase >= PhaseStates.Length || phase == _appliedPhase) return;
        _appliedPhase = phase;
        animator.ResetTrigger("TURN_AROUND");
        animator.ResetTrigger("AWAKE");
        animator.ResetTrigger("WALL_CRUSH");
        int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (current == PhaseHashes[phase] || current == DeathStateHash) return;
        animator.Play(PhaseHashes[phase], 0, 0f);
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_carrier == null || IsDead || _carrier.AnimatorInyector == null) return;
        _carrier.AnimatorInyector.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        // A lethal hit runs vanilla OnDeath on this copy (tree stopped, DEATH).
        if (_carrier == null || dead) return;
        // Vanilla back hit: flash and IsHurt, which turns the carrier into a chase. The guest's copy
        // already applied the front guard before reporting.
        if (_carrier.AnimatorInyector != null) _carrier.AnimatorInyector.TriggerColorFlash();
        if (_behaviour != null) _behaviour.Damage();
    }

    internal override void ApplyDeath()
    {
        if (_carrier == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_behaviour != null)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopAllCoroutines();
        }
        StopFollowerMotion();
        _carrier.IsChasing = false;
        if (_carrier.DamageArea != null && _carrier.DamageArea.DamageAreaCollider != null)
            _carrier.DamageArea.DamageAreaCollider.enabled = false;
        Animator animator = _carrier.Animator;
        if (animator == null) return;
        animator.SetTrigger("DEATH");
        if (animator.GetCurrentAnimatorStateInfo(0).shortNameHash != DeathStateHash)
            animator.Play(DeathStateHash, 0, 0f);
    }

    internal static bool TryGetOnlineAuthority(BellCarrierBehaviour behaviour, out BellCarrierEnemySyncHandler handler)
    {
        handler = null;
        if (behaviour == null || !EnemySyncManager.IsConnected) return false;
        return ByBehaviour.TryGetValue(behaviour, out handler) && handler != null && handler._isAuthority;
    }

    internal static bool IsFollowerAnimator(Animator animator) =>
        animator != null && EnemySyncManager.IsConnected && FollowersByAnimator.ContainsKey(animator);
}

/// <summary>
/// Authority, online: TargetInLine needs the first hit of a 15-unit ray ahead to be tagged Penitent,
/// which a collider-less puppet never is. When vanilla found no Penitent, a puppet ahead within the
/// ray's reach, at a height the ray would cross its body, with nothing hit before it, counts too.
/// </summary>
[HarmonyPatch(typeof(BellCarrierBehaviour), "CheckCollision")]
internal static class BellCarrierTargetInLinePatch
{
    private const float RayLength = 15f;
    // The ray runs at the carrier's feet; a Penitent body spans about two units above its feet.
    private const float BodyBelowFeet = 0.3f;
    private const float BodyAboveFeet = 1.9f;

    private static readonly MethodInfo TargetInLineSetter =
        AccessTools.PropertySetter(typeof(BellCarrierBehaviour), nameof(BellCarrierBehaviour.TargetInLine));

    [HarmonyPostfix]
    private static void Postfix(BellCarrierBehaviour __instance)
    {
        if (__instance == null || __instance.TargetInLine || TargetInLineSetter == null) return;
        if (!BellCarrierEnemySyncHandler.TryGetOnlineAuthority(__instance, out BellCarrierEnemySyncHandler handler)) return;
        BellCarrierEnemy carrier = handler.Carrier;
        if (carrier == null || Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null) return;

        Vector2 origin = __instance.transform.position;
        float direction = carrier.Status.Orientation == EntityOrientation.Right ? 1f : -1f;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player == null || !player.gameObject.activeInHierarchy) continue;
            Vector2 feet = player.transform.position;
            float ahead = (feet.x - origin.x) * direction;
            if (ahead <= 0f || ahead > RayLength) continue;
            if (origin.y < feet.y - BodyBelowFeet || origin.y > feet.y + BodyAboveFeet) continue;
            // Vanilla takes the first hit only: anything nearer than the puppet blocks the line.
            if (Physics2D.Raycast(origin, Vector2.right * direction, ahead, __instance.RaycastTarget).collider != null) continue;
            TargetInLineSetter.Invoke(__instance, new object[] { true });
            return;
        }
    }
}

/// <summary>Followers: StartRun would start the run (input and speed); motion comes from snapshots.</summary>
[HarmonyPatch(typeof(BellCarrierStartRunBehaviour), nameof(BellCarrierStartRunBehaviour.OnStateUpdate))]
internal static class BellCarrierFollowerStartRunPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator) => !BellCarrierEnemySyncHandler.IsFollowerAnimator(animator);
}

/// <summary>Followers: Running feeds the horizontal input every frame; motion comes from snapshots.</summary>
[HarmonyPatch(typeof(BellCarrierRunningBehaviour), nameof(BellCarrierRunningBehaviour.OnStateUpdate))]
internal static class BellCarrierFollowerRunningPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator) => !BellCarrierEnemySyncHandler.IsFollowerAnimator(animator);
}

/// <summary>Followers: Idle plays TurnAround on its own; the authority's turn arrives as a state.</summary>
[HarmonyPatch(typeof(BellCarrierIdleBehaviour), nameof(BellCarrierIdleBehaviour.OnStateUpdate))]
internal static class BellCarrierFollowerIdlePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator) => !BellCarrierEnemySyncHandler.IsFollowerAnimator(animator);
}

/// <summary>Followers: TurnAround's exit reverses the facing; facing comes from snapshots.</summary>
[HarmonyPatch(typeof(BellCarrierTurnAroundBehaviour), nameof(BellCarrierTurnAroundBehaviour.OnStateExit))]
internal static class BellCarrierFollowerTurnAroundPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator) => !BellCarrierEnemySyncHandler.IsFollowerAnimator(animator);
}

/// <summary>Followers: WallCrash pushes the carrier with a MotionLerper; position comes from snapshots.</summary>
[HarmonyPatch(typeof(BellCarrierWallCrushBehaviour), nameof(BellCarrierWallCrushBehaviour.OnStateEnter))]
internal static class BellCarrierFollowerWallCrushPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator) => !BellCarrierEnemySyncHandler.IsFollowerAnimator(animator);
}
