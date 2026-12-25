using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.WallEnemy.AI;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using WallEnemyEnemy = Gameplay.GameControllers.Enemies.WallEnemy.WallEnemy;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the wall enemies (<see cref="WallEnemyEnemy"/>: WallEnemy and RangedWallEnemy,
/// left and right, and the snow variant).
///
/// Stationary: while a player is in its sensor it attacks on a cooldown. Vanilla sensors only see the
/// local Penitent, so the authority also counts remote players standing in the sensor. Each attack is
/// relayed; its clip events arm the weapon or fire the projectile on every copy, hurting only that
/// copy's own Penitent.
/// </summary>
public sealed class WallEnemySyncHandler : EnemySyncHandler
{
    private static readonly int AttackTrigger = Animator.StringToHash("ATTACK");
    private static readonly int DeathTrigger = Animator.StringToHash("DEATH");

    private WallEnemyEnemy _wall;
    private WallEnemyBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _replaying;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _wall = Enemy as WallEnemyEnemy;
        if (_wall != null) _behaviour = _wall.GetComponentInChildren<WallEnemyBehaviour>();
    }

    internal override bool IsWalking => false;
    // No hurt state, so followers need the hit cue for the blink.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replaying;
    internal bool IsAuthority => _isAuthority;

    private bool IsDead => _wall == null || _wall.Status.Dead;

    internal override void SetAuthority(bool authority) => _isAuthority = authority;

    internal override void SetTarget(GameObject target)
    {
        if (_wall != null && target != null) _wall.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _wall.entityCurrentState = (EntityStates)state;
    }

    /// <summary>True while a remote player stands where the enemy would see the Penitent.</summary>
    internal bool SeesRemotePlayer()
    {
        if (_behaviour == null || _behaviour.CollisionSensor == null ||
            Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null) return false;
        Collider2D sensor = _behaviour.CollisionSensor.SensorCollider2D;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
            if (player != null && player.gameObject.activeInHierarchy && EnemyRemotePerception.IsPuppetInSensor(player.gameObject, sensor))
                return true;
        return false;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _behaviour == null || _wall.Animator == null) return false;
        _replaying = true;
        try { _behaviour.Attack(); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_wall.Audio != null) _wall.Audio.PlayDamage();
        if (_wall.DamageEffect != null) _wall.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death state's behaviour destroys the object, which also restores the climbable wall.
        if (_wall == null || _deathPlayed || _wall.Animator == null) return;
        _deathPlayed = true;
        _wall.Animator.ResetTrigger(AttackTrigger);
        _wall.Animator.SetTrigger(DeathTrigger);
    }

    internal void NoteNativeDeath() => _deathPlayed = true;
}

/// <summary>
/// Followers do not attack on their own. On the authority, a remote player in the sensor counts as
/// seen for this update only, so vanilla's own flag (the local Penitent) is left as it was.
/// </summary>
[HarmonyPatch(typeof(WallEnemyBehaviour), nameof(WallEnemyBehaviour.OnUpdate))]
internal static class WallEnemyUpdatePatch
{
    private static readonly System.Reflection.MethodInfo PlayerSeenSetter =
        AccessTools.PropertySetter(typeof(Gameplay.GameControllers.Enemies.Framework.IA.EnemyBehaviour), "PlayerSeen");

    [HarmonyPrefix]
    private static bool Prefix(WallEnemyBehaviour __instance, out bool __state)
    {
        __state = false;
        if (!EnemySyncManager.IsConnected) return true;
        WallEnemySyncHandler handler = __instance.GetComponentInParent<WallEnemySyncHandler>();
        if (handler == null) return true;
        if (!handler.IsAuthority) return false;
        if (PlayerSeenSetter != null && !__instance.PlayerSeen && handler.SeesRemotePlayer())
        {
            PlayerSeenSetter.Invoke(__instance, new object[] { true });
            __state = true;
        }
        return true;
    }

    [HarmonyPostfix]
    private static void Postfix(WallEnemyBehaviour __instance, bool __state)
    {
        if (__state) PlayerSeenSetter.Invoke(__instance, new object[] { false });
    }
}

[HarmonyPatch(typeof(WallEnemyBehaviour), nameof(WallEnemyBehaviour.Attack))]
internal static class WallEnemyAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(WallEnemyBehaviour __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

[HarmonyPatch(typeof(WallEnemyEnemy), nameof(WallEnemyEnemy.Damage), new[] { typeof(Hit) })]
internal static class WallEnemyNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(WallEnemyEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<WallEnemySyncHandler>()?.NoteNativeDeath();
    }
}
