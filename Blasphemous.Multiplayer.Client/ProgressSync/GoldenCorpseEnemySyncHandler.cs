using Gameplay.GameControllers.Enemies.GoldenCorpse.AI;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the golden corpses (<see cref="Gameplay.GameControllers.Enemies.GoldenCorpse.GoldenCorpse"/>):
/// they cannot die; a hit puts them back to sleep for a while.
///
/// The authority runs vanilla. A follower takes position, facing and walking from snapshots, and
/// awake/napping as SpecialState. A follower's hit is sent to the authority, reusing the prop
/// event's "a follower's player did something" op.
/// </summary>
public sealed class GoldenCorpseEnemySyncHandler : EnemySyncHandler
{
    private Gameplay.GameControllers.Enemies.GoldenCorpse.GoldenCorpse _corpse;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private const byte Awake = 1;
    private const byte Napping = 2;
    private int _mirrored = -1;
    private bool _wasAwake;

    protected override void OnAttach() => _corpse = Enemy as Gameplay.GameControllers.Enemies.GoldenCorpse.GoldenCorpse;

    internal override bool IsWalking => _corpse != null && _corpse.Animator != null && _corpse.Animator.GetBool("WALK");
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    private bool IsDead => _corpse == null || _corpse.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_corpse == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        _mirrored = -1;
        if (_corpse.Behaviour == null) return;
        if (!authority)
        {
            _corpse.Behaviour.CancelInvoke("Awaken");
            _corpse.Behaviour.StopBehaviour();
            _corpse.Behaviour.StopMovement();
        }
        else if (wasFollower && !IsDead)
        {
            if (_corpse.Behaviour.isAwake)
            {
                if (!_corpse.Behaviour.isNapping) _corpse.Behaviour.StartBehaviour();
            }
            // Every copy is a follower until the server names the host, which cancelled its own wake-up call.
            else if (_corpse.Behaviour.startAwaken && !_wasAwake) _corpse.Behaviour.Invoke("Awaken", 1f);
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_corpse != null && target != null) _corpse.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _corpse.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_corpse.Status.Orientation != facing) _corpse.SetOrientation(facing);
        if (_isAuthority || _corpse.AnimatorInyector == null) return;
        if (walking) _corpse.AnimatorInyector.Walk();
        else _corpse.AnimatorInyector.StopWalk();
    }

    internal override bool BlockFollowerBehaviourStart => true;

    internal override byte SpecialState
    {
        get
        {
            if (_corpse == null || _corpse.Behaviour == null) return 0;
            int state = 0;
            if (_corpse.Behaviour.isAwake) state |= Awake;
            if (_corpse.Behaviour.isNapping) state |= Napping;
            return (byte)state;
        }
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state == _mirrored || _corpse.Behaviour == null || _corpse.AnimatorInyector == null) return;
        _mirrored = state;
        _corpse.Behaviour.isAwake = (state & Awake) != 0;
        _wasAwake |= _corpse.Behaviour.isAwake;
        _corpse.Behaviour.isNapping = (state & Napping) != 0;
        if (_corpse.Animator != null) _corpse.Animator.speed = 1f;
        if (_corpse.Behaviour.isAwake && !_corpse.Behaviour.isNapping)
        {
            _corpse.AnimatorInyector.PlayAwaken();
            return;
        }
        _corpse.AnimatorInyector.PlaySleep();
        SetHittable(false);
    }

    internal void FinishWaking()
    {
        if (_corpse != null && _corpse.Behaviour != null && _corpse.Behaviour.isAwake && !_corpse.Behaviour.isNapping)
            SetHittable(true);
    }

    private void SetHittable(bool hittable)
    {
        if (_corpse.DamageArea != null && _corpse.DamageArea.DamageAreaCollider != null)
            _corpse.DamageArea.DamageAreaCollider.enabled = hittable;
        _corpse.DamageByContact = hittable;
    }

    internal void ReportHit()
    {
        if (_corpse.Audio != null) _corpse.Audio.PlayHit();
        SetHittable(false);
        EnemyPropSync.Send(_corpse, PropGuarded, 1, _corpse.transform.position);
    }

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName)
    {
        if (op != PropGuarded || !_isAuthority || IsDead || _corpse.Behaviour == null || _corpse.Behaviour.isNapping) return;
        _corpse.Behaviour.Damage();
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_corpse.Audio != null) _corpse.Audio.PlayHit();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_corpse == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_corpse.Behaviour != null)
        {
            _corpse.Behaviour.StopBehaviour();
            _corpse.Behaviour.StopMovement();
        }
        if (_corpse.DamageArea != null && _corpse.DamageArea.DamageAreaCollider != null)
            _corpse.DamageArea.DamageAreaCollider.enabled = false;
        if (_corpse.AnimatorInyector != null) _corpse.AnimatorInyector.Death();
    }

    internal static GoldenCorpseEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<GoldenCorpseEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        GoldenCorpseEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>A follower runs no sleep timer.</summary>
[HarmonyPatch]
internal static class GoldenCorpseFollowerUpdatePatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(GoldenCorpseBehaviour), "OnUpdate");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !GoldenCorpseEnemySyncHandler.IsFollower(__instance);
}

/// <summary>Only the authority wakes corpses: the room's awakener picks them at random.</summary>
[HarmonyPatch]
internal static class GoldenCorpseFollowerWakePatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(GoldenCorpseBehaviour), "Awaken");
        yield return AccessTools.Method(typeof(GoldenCorpseBehaviour), "SleepForever");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !GoldenCorpseEnemySyncHandler.IsFollower(__instance);
}

/// <summary>The end of the wake clip makes a follower hittable, without starting its tree.</summary>
[HarmonyPatch(typeof(GoldenCorpseBehaviour), "OnAwakeAnimationFinished")]
internal static class GoldenCorpseFollowerAwokenPatch
{
    [HarmonyPrefix]
    private static bool Prefix(GoldenCorpseBehaviour __instance)
    {
        GoldenCorpseEnemySyncHandler handler = GoldenCorpseEnemySyncHandler.Of(__instance);
        if (handler == null || handler.IsAuthority) return true;
        handler.FinishWaking();
        return false;
    }
}

/// <summary>A hit never costs a corpse health, so the usual damage report never fires: ask the authority.</summary>
[HarmonyPatch(typeof(GoldenCorpseBehaviour), "Damage")]
internal static class GoldenCorpseFollowerHitPatch
{
    [HarmonyPrefix]
    private static bool Prefix(GoldenCorpseBehaviour __instance)
    {
        GoldenCorpseEnemySyncHandler handler = GoldenCorpseEnemySyncHandler.Of(__instance);
        if (handler == null || handler.IsAuthority) return true;
        handler.ReportHit();
        return false;
    }
}
