using Framework.FrameworkCore;
using Gameplay.GameControllers.Enemies.CauldronNun.AI;
using Gameplay.GameControllers.Enemies.CauldronNun.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using NunEnemy = Gameplay.GameControllers.Enemies.CauldronNun.CauldronNun;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the chain-pulling nun (<see cref="NunEnemy"/>, EV14, Convent).
///
/// It never moves: on a timer it pulls its chain, and an event in that clip sets off the room's
/// cauldron traps. Only the authority's timer runs; each pull is relayed as an EnemyAttack and
/// replayed, so every copy's traps fire together and hurt only its own Penitent.
/// </summary>
public sealed class CauldronNunEnemySyncHandler : EnemySyncHandler
{
    private static readonly int CastTrigger = Animator.StringToHash("CAST");

    private NunEnemy _nun;
    private bool _isAuthority = true;
    private bool _replaying;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _nun = Enemy as NunEnemy;
        // Online nothing is the authority until it is decided, or the first frame pulls the chain.
        _isAuthority = !EnemySyncManager.IsConnected;
    }

    internal override bool IsWalking => false;
    // No hurt state (Hurt() is empty in vanilla), so followers need the hit cue for the flash.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replaying;
    internal bool IsAuthority => _isAuthority;

    private bool IsDead => _nun == null || _nun.Status.Dead;

    internal override void SetAuthority(bool authority) => _isAuthority = authority;

    internal override void SetTarget(GameObject target)
    {
        if (_nun != null && target != null) _nun.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _nun.entityCurrentState = (EntityStates)state;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _nun.AnimatorInyector == null) return false;
        _replaying = true;
        try { _nun.AnimatorInyector.PullChain(); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (!IsDead && _nun.colorFlash != null) _nun.colorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death state's behaviour destroys the object.
        if (_nun == null || _deathPlayed || _nun.Behaviour == null) return;
        _deathPlayed = true;
        if (_nun.DamageArea != null && _nun.DamageArea.DamageAreaCollider != null)
            _nun.DamageArea.DamageAreaCollider.enabled = false;
        if (_nun.Animator != null) _nun.Animator.ResetTrigger(CastTrigger);
        _nun.Behaviour.Death();
    }

    internal void NoteNativeDeath() => _deathPlayed = true;
}

[HarmonyPatch(typeof(CauldronNunBehaviour), nameof(CauldronNunBehaviour.OnUpdate))]
internal static class CauldronNunFollowerUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(CauldronNunBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected) return true;
        CauldronNunEnemySyncHandler handler = __instance.GetComponentInParent<CauldronNunEnemySyncHandler>();
        return handler == null || handler.IsAuthority;
    }
}

[HarmonyPatch(typeof(CauldronNunAnimatorInyector), nameof(CauldronNunAnimatorInyector.PullChain))]
internal static class CauldronNunAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(CauldronNunAnimatorInyector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

[HarmonyPatch(typeof(NunEnemy), nameof(NunEnemy.Damage), new[] { typeof(Hit) })]
internal static class CauldronNunNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(NunEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<CauldronNunEnemySyncHandler>()?.NoteNativeDeath();
    }
}
