using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Roller.AI;
using Gameplay.GameControllers.Enemies.Projectiles;
using Gameplay.GameControllers.Enemies.Roller.Animator;
using Gameplay.GameControllers.Enemies.Roller.Attack;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using RollerEnemy = Gameplay.GameControllers.Enemies.Roller.Roller;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the roller (<see cref="RollerEnemy"/>, EN20, spawn target roller).
///
/// Vanilla: no tree. RollerBehaviour.OnUpdate measures the distance to Enemy.Target; within
/// EscapeDistance it rolls away in a random direction (ROLLING, input, damage collider and contact
/// damage off) until out of ShotDistance or MaxRollingTime, then stops, faces the target and
/// charges a shot. While charging, or while its visual sensor touches a player, a cooldown raises
/// ATTACK; the Attack clip's LaunchProjectile event fires a straight projectile in the facing
/// direction, which hurts what its attack area touches (the local Penitent). The hearing sensor
/// only turns it toward the target. Death: DEATH, whose clip event destroys the object.
///
/// Online, the authority runs that against EnemySync's committed target; puppets count in both
/// sensors (<see cref="EnemyRemotePerception"/>). Followers disable the behaviour and the
/// controller and take position and facing from snapshots. SpecialState bit 0 is IsRolling: the
/// follower mirrors ROLLING, the damage collider, contact damage and the rolling sound. Each ATTACK
/// is relayed (EnemyAttack); the follower raises its own ATTACK, and its clip fires its own
/// projectile, which can only hurt its local Penitent; the copies' shots are paired and share their
/// destruction (<see cref="EnemyShotTracker"/>). Hits blink. Execution disabled online.
/// </summary>
public sealed class RollerEnemySyncHandler : EnemySyncHandler
{
    private const byte BitRolling = 1;
    private static readonly int RollingParam = Animator.StringToHash("ROLLING");

    private readonly EnemyRemotePerception _perception = new EnemyRemotePerception();
    private RollerEnemy _roller;
    private RollerBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _followerRolling;
    private EnemyShotTracker _shots;

    protected override void OnAttach()
    {
        _roller = Enemy as RollerEnemy;
        if (_roller == null) return;
        _shots = new EnemyShotTracker(_roller);
        _behaviour = _roller.EnemyBehaviour as RollerBehaviour;
        if (_behaviour == null) _behaviour = _roller.GetComponent<RollerBehaviour>();
    }

    internal override bool IsWalking => false;
    // No hurt clip, only a blink, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    private bool IsDead => _roller == null || _roller.Status.Dead;

    internal override byte SpecialState => _behaviour != null && _behaviour.IsRolling ? BitRolling : (byte)0;

    internal override void OnSyncUpdate()
    {
        if (_behaviour == null || IsDead) return;
        if (!_isAuthority)
        {
            // The behaviour is a plain component that may be enabled again by a late Start.
            if (_behaviour.enabled) _behaviour.enabled = false;
            return;
        }
        // Authority, online: puppets in the visual/hearing sensors count like the Penitent.
        if (EnemySyncManager.IsConnected) _perception.DrivePerception(_behaviour, out bool _, out bool _, out bool _);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_roller == null || _behaviour == null) return;
        _isAuthority = authority;
        _shots?.ResetPairing();
        bool alive = !IsDead;
        _behaviour.enabled = authority && alive;
        if (_roller.Controller != null) _roller.Controller.enabled = authority && alive;
        if (authority)
        {
            _followerRolling = false;
            return;
        }

        _perception.ClearMirrors();
        if (_roller.Input != null) _roller.Input.HorizontalInput = 0f;
        if (Core.Logic.Penitent != null) _roller.Target = Core.Logic.Penitent.gameObject;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_roller != null && target != null) _roller.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_roller == null || IsDead) return;
        _roller.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_roller.Status.Orientation != facing) _roller.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _roller == null || IsDead) return;
        bool rolling = (state & BitRolling) != 0;
        if (rolling == _followerRolling) return;
        _followerRolling = rolling;

        // Vanilla Roll/StopMovement, without the input (position comes from snapshots). The bool is
        // set directly: vanilla Rolling() also resets ATTACK, which could drop a relayed shot.
        Animator animator = _roller.Animator;
        if (animator != null) animator.SetBool(RollingParam, rolling);
        if (_roller.DamageCollider != null) _roller.DamageCollider.enabled = !rolling;
        _roller.DamageByContact = !rolling;
        if (_roller.Audio == null) return;
        if (rolling) _roller.Audio.PlayRolling();
        else _roller.Audio.StopRolling();
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_roller == null || IsDead || _roller.AnimatorInjector == null) return false;
        // The shot flies the way the roller faces when the clip fires.
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_roller.Status.Orientation != facing) _roller.SetOrientation(facing);
        _roller.AnimatorInjector.Attack();
        return true;
    }

    // Any copy: its launcher just fired this shot.
    internal void OnShotFired(Component projectile) => _shots?.OnLocalShot(projectile, _isAuthority);

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName) =>
        _shots?.ApplyRemote(op, index, _isAuthority);

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_roller == null || IsDead || _roller.DamageEffect == null) return;
        _roller.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_roller == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_roller.DamageEffect != null) _roller.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyDeath()
    {
        // Vanilla Roller.Damage on death: damage collider off, DEATH; the clip's event destroys it.
        if (_roller == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_behaviour != null) _behaviour.enabled = false;
        if (_roller.Input != null) _roller.Input.HorizontalInput = 0f;
        if (_roller.Audio != null) _roller.Audio.StopRolling();
        if (_roller.DamageCollider != null) _roller.DamageCollider.enabled = false;
        if (_roller.AnimatorInjector != null) _roller.AnimatorInjector.Death();
    }
}

/// <summary>Authority: relays each shot (ATTACK) to followers as an EnemyAttack packet.</summary>
[HarmonyLib.HarmonyPatch(typeof(RollerAnimatorInjector), nameof(RollerAnimatorInjector.Attack))]
internal static class RollerAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(RollerAnimatorInjector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

/// <summary>
/// Vanilla FireProjectile (shoot in the facing direction, bounce back at the roller), keeping the
/// shot so its destruction is shared across copies.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(RollerAttack), nameof(RollerAttack.FireProjectile))]
internal static class RollerFireProjectilePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(RollerAttack __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance.launcher == null || __instance.EntityOwner == null) return true;
        RollerEnemySyncHandler handler = __instance.EntityOwner.GetComponent<RollerEnemySyncHandler>();
        if (handler == null) return true;

        Vector2 dir = __instance.EntityOwner.Status.Orientation != EntityOrientation.Right ? Vector2.left : Vector2.right;
        AcceleratedProjectile projectile = __instance.launcher.Shoot(dir) as AcceleratedProjectile;
        if (projectile == null) return false;
        projectile.SetBouncebackData(__instance.launcher.projectileSource, Vector2.zero, 10);
        handler.OnShotFired(projectile);
        return false;
    }
}
