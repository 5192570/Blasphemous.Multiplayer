using Framework.FrameworkCore;
using Gameplay.GameControllers.Effects.Entity;
using Gameplay.GameControllers.Enemies.CrossCanyon;
using Gameplay.GameControllers.Enemies.PatrollingFlyingEnemy.AI;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using FlyerEnemy = Gameplay.GameControllers.Enemies.PatrollingFlyingEnemy.PatrollingFlyingEnemy;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the patrolling flyers (<see cref="FlyerEnemy"/>): the cherub cages
/// (CollectibleCherubCaptor, EV09), the small flyer (EV17) and the cannon flyer (EV29).
///
/// They ignore players: the behaviour follows a spline on a timer. Every copy keeps that timer
/// running, so a copy that takes over authority carries on from the same place. A follower does not
/// move itself; position and facing come from snapshots. SpecialState carries the patrol phase
/// (bits 0-6) and, for the cannon flyer, whether its cannons are at the 45 degree step (bit 7).
///
/// The cannon flyer's <see cref="CrossCannon"/> fires on its own timer. Only the authority's timer
/// runs; each volley is relayed as an EnemyAttack and replayed, so every copy's shots hurt only its
/// own Penitent.
///
/// A cherub's rescue (flag, popup) is vanilla OnDeath, so the synced death gives it to every player
/// in the room; players elsewhere get it through the mod's existing CherubHelper progress sync.
/// </summary>
public sealed class PatrollingFlyingEnemySyncHandler : EnemySyncHandler
{
    private const int PhaseSteps = 127;
    private const int CannonBit = 0x80;

    private FlyerEnemy _flyer;
    private PatrollingFlyingEnemyBehaviour _behaviour;
    private CrossCannon _cannon;
    private Quaternion _cannonBase;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _replaying;

    protected override void OnAttach()
    {
        _flyer = Enemy as FlyerEnemy;
        if (_flyer == null) return;
        _behaviour = _flyer.GetComponent<PatrollingFlyingEnemyBehaviour>();
        _cannon = _flyer.GetComponentInChildren<CrossCannon>();
        if (_cannon != null) _cannonBase = _cannon.transform.localRotation;
    }

    internal override bool IsWalking => false;
    // The flyer has no hurt state, so followers need the hit cue for the flash.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replaying;
    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _flyer == null || _flyer.Status.Dead;

    // Cannons are 90 degrees apart and turn 45 degrees per volley, so only odd or even matters.
    private bool CannonTurned =>
        _cannon != null && Quaternion.Angle(_cannonBase, _cannon.transform.localRotation) % 90f > 22.5f &&
        Quaternion.Angle(_cannonBase, _cannon.transform.localRotation) % 90f < 67.5f;

    internal override byte SpecialState
    {
        get
        {
            if (_behaviour == null || _behaviour.secondsToFullLoop <= 0f) return 0;
            float phase = Mathf.Repeat(PatrolClock.Of(_behaviour) / _behaviour.secondsToFullLoop, 1f);
            // 254 is reserved for the execution window: with the cannon bit, stop at 253.
            int state = Mathf.Clamp((int)(phase * PhaseSteps), 0, PhaseSteps - 2);
            return (byte)(CannonTurned ? state | CannonBit : state);
        }
    }

    internal override void SetAuthority(bool authority) => _isAuthority = authority;

    internal override void SetTarget(GameObject target)
    {
        if (_flyer != null && target != null) _flyer.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_flyer == null || IsDead) return;
        _flyer.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_flyer.Status.Orientation == facing) return;
        _behaviour?.OnTurning?.Invoke();
        _flyer.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || _behaviour == null || _behaviour.secondsToFullLoop <= 0f) return;

        float loop = _behaviour.secondsToFullLoop;
        float wanted = (state & ~CannonBit) / (float)PhaseSteps * loop;
        float error = Mathf.Repeat(wanted - PatrolClock.Of(_behaviour) + loop * 0.5f, loop) - loop * 0.5f;
        // The local clock runs between snapshots; only pull it back when it has really drifted.
        if (Mathf.Abs(error) > loop * 3f / PhaseSteps) PatrolClock.Set(_behaviour, wanted);

        bool turned = (state & CannonBit) != 0;
        if (_cannon != null && turned != CannonTurned)
            _cannon.transform.localRotation = turned ? _cannonBase * Quaternion.Euler(0f, 0f, -45f) : _cannonBase;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _cannon == null) return false;
        _replaying = true;
        try { CannonVolley.Shoot(_cannon); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        _flyer.GetComponentInChildren<ColorFlash>()?.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death clip's state behaviour destroys the object.
        if (_behaviour == null || _deathPlayed || _flyer.AnimatorInyector == null) return;
        _deathPlayed = true;
        _behaviour.Death();
    }

    /// <summary>Vanilla Damage already started the death clip on a local killing hit.</summary>
    internal void NoteNativeDeath() => _deathPlayed = true;

    internal static PatrollingFlyingEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<PatrollingFlyingEnemySyncHandler>();
    }

    private static class PatrolClock
    {
        private static readonly AccessTools.FieldRef<PatrollingFlyingEnemyBehaviour, float> Counter =
            AccessTools.FieldRefAccess<PatrollingFlyingEnemyBehaviour, float>("_updateCounter");

        internal static float Of(PatrollingFlyingEnemyBehaviour behaviour) => Counter(behaviour);
        internal static void Set(PatrollingFlyingEnemyBehaviour behaviour, float value) => Counter(behaviour) = value;
    }

    private static class CannonVolley
    {
        private static readonly System.Reflection.MethodInfo ShootCannons = AccessTools.Method(typeof(CrossCannon), "ShootCannons");

        internal static void Shoot(CrossCannon cannon) => ShootCannons?.Invoke(cannon, null);
    }
}

/// <summary>A follower keeps the patrol clock running but leaves position and facing to snapshots.</summary>
[HarmonyPatch(typeof(PatrollingFlyingEnemyBehaviour), "FollowPathUpdate")]
internal static class PatrollingFlyingFollowerPathPatch
{
    private static readonly AccessTools.FieldRef<PatrollingFlyingEnemyBehaviour, float> Counter =
        AccessTools.FieldRefAccess<PatrollingFlyingEnemyBehaviour, float>("_updateCounter");

    [HarmonyPrefix]
    private static bool Prefix(PatrollingFlyingEnemyBehaviour __instance)
    {
        PatrollingFlyingEnemySyncHandler handler = PatrollingFlyingEnemySyncHandler.Of(__instance);
        if (handler == null || !handler.IsFollowerCopy || __instance.secondsToFullLoop <= 0f) return true;
        Counter(__instance) = (Counter(__instance) + Time.deltaTime) % __instance.secondsToFullLoop;
        return false;
    }
}

/// <summary>A follower's cannons fire only when the authority's volley arrives.</summary>
[HarmonyPatch(typeof(CrossCannon), "Update")]
internal static class PatrollingFlyingFollowerCannonPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CrossCannon __instance)
    {
        PatrollingFlyingEnemySyncHandler handler = PatrollingFlyingEnemySyncHandler.Of(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>Authority: forwards each volley to followers.</summary>
[HarmonyPatch(typeof(CrossCannon), "ShootCannons")]
internal static class PatrollingFlyingCannonSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(CrossCannon __instance)
    {
        if (__instance.GetComponentInParent<FlyerEnemy>() != null) EnemyAttackRelay.NotifyIfAuthority(__instance);
    }
}

/// <summary>A local killing hit runs vanilla Damage, which starts the death clip itself.</summary>
[HarmonyPatch(typeof(FlyerEnemy), nameof(FlyerEnemy.Damage), new[] { typeof(Hit) })]
internal static class PatrollingFlyingNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(FlyerEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<PatrollingFlyingEnemySyncHandler>()?.NoteNativeDeath();
    }
}
