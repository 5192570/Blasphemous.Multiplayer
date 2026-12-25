using Framework.FrameworkCore;
using Gameplay.GameControllers.Enemies.ChimeRinger.AI;
using Gameplay.GameControllers.Enemies.ChimeRinger.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using RingerEnemy = Gameplay.GameControllers.Enemies.ChimeRinger.ChimeRinger;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the bell ringer (<see cref="RingerEnemy"/>, EV13).
///
/// Built like the chain-pulling nun: it never moves, and on a timer it rings, which sets off the
/// scene's traps from a clip event. Only the authority's timer runs; each ring is relayed and
/// replayed, so every copy's traps fire together and hurt only its own Penitent.
/// </summary>
public sealed class ChimeRingerEnemySyncHandler : EnemySyncHandler
{
    private static readonly int CastTrigger = Animator.StringToHash("CAST");
    private static readonly int HurtTrigger = Animator.StringToHash("HURT");

    private RingerEnemy _ringer;
    private bool _isAuthority = true;
    private bool _replaying;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _ringer = Enemy as RingerEnemy;
        // Online nothing is the authority until it is decided.
        _isAuthority = !EnemySyncManager.IsConnected;
    }

    internal override bool IsWalking => false;
    // HURT is a trigger, not EntityStates.Hurt, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replaying;
    internal bool IsAuthority => _isAuthority;

    private bool IsDead => _ringer == null || _ringer.Status.Dead;

    internal override void SetAuthority(bool authority) => _isAuthority = authority;

    internal override void SetTarget(GameObject target)
    {
        if (_ringer != null && target != null) _ringer.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _ringer.entityCurrentState = (EntityStates)state;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _ringer.AnimatorInyector == null) return false;
        _replaying = true;
        try { _ringer.AnimatorInyector.Ring(); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_ringer.colorFlash != null) _ringer.colorFlash.TriggerColorFlash();
        if (_ringer.AnimatorInyector != null) _ringer.AnimatorInyector.Hurt();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death state's behaviour destroys the object.
        if (_ringer == null || _deathPlayed || _ringer.Behaviour == null) return;
        _deathPlayed = true;
        if (_ringer.DamageArea != null && _ringer.DamageArea.DamageAreaCollider != null)
            _ringer.DamageArea.DamageAreaCollider.enabled = false;
        if (_ringer.Animator != null)
        {
            _ringer.Animator.ResetTrigger(CastTrigger);
            _ringer.Animator.ResetTrigger(HurtTrigger);
        }
        _ringer.Behaviour.Death();
    }

    internal void NoteNativeDeath() => _deathPlayed = true;
}

[HarmonyPatch(typeof(ChimeRingerBehaviour), nameof(ChimeRingerBehaviour.OnUpdate))]
internal static class ChimeRingerFollowerUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(ChimeRingerBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected) return true;
        ChimeRingerEnemySyncHandler handler = __instance.GetComponentInParent<ChimeRingerEnemySyncHandler>();
        return handler == null || handler.IsAuthority;
    }
}

[HarmonyPatch(typeof(ChimeRingerAnimatorInyector), nameof(ChimeRingerAnimatorInyector.Ring))]
internal static class ChimeRingerAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(ChimeRingerAnimatorInyector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

[HarmonyPatch(typeof(RingerEnemy), nameof(RingerEnemy.Damage), new[] { typeof(Hit) })]
internal static class ChimeRingerNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(RingerEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<ChimeRingerEnemySyncHandler>()?.NoteNativeDeath();
    }
}
