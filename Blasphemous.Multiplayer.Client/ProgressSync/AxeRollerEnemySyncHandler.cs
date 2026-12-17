using System.Reflection;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Roller.AI;
using Gameplay.GameControllers.Enemies.Roller.Animator;
using Gameplay.GameControllers.Enemies.Roller.Attack;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using AxeRollerEnemy = Gameplay.GameControllers.Enemies.Roller.AxeRoller;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the axe roller (<see cref="AxeRollerEnemy"/>, EN201, spawn target axeroller).
///
/// Vanilla: no tree. AxeRollerBehaviour.OnUpdate: when Enemy.Target is within EscapeDistance and in
/// its vision cone, AnticipateRoll raises ROLLING; the roll clip's StartMoving event calls Roll()
/// (input forward, ghost trail, and the rolling melee attack armed on enter), and it stops after
/// MaxRollingTime or at a wall/ledge (StopMovement), then faces the target. While it sees the
/// target (or after a roll) a cooldown raises ATTACK; the clip's LaunchProjectile event throws a
/// curved axe at <c>Core.Logic.Penitent</c>, clamped to MaxProjectileDistance. A hit blinks, plays
/// HURT with a 0.55 s DOMoveX push away from the attacker (at most 3 times) and makes it roll away
/// if it cannot see the Penitent. Death: DEATH; the clip's event destroys it.
///
/// Online, the authority runs that against EnemySync's committed target (the vision cone sees
/// puppets, VisionConeRemotePlayerPatch). The axe aim is redirected (<see cref="AxeRollerAimPatch"/>):
/// the authority throws at its target, a follower at the nearest player on the side it faces.
/// Followers disable the behaviour and the controller and take position and facing from snapshots.
/// SpecialState bit 0 is IsRolling (ROLLING; the clip's own StartMoving event then arms the rolling
/// melee on the follower, so its roll hurts its local Penitent; StopMovement when it ends), bit 1 is
/// IsHurting (HURT once). The push tween and the roll-away on a hit run only on the authority. Each
/// ATTACK is relayed; the follower's own clip throws its own axe, and the copies' axes are paired and
/// share their destruction (<see cref="EnemyShotTracker"/>). Execution disabled online.
/// Not mirrored: the authority rolling back when a guest guards its roll (a guard on the guest's
/// screen only turns that screen's copy, whose position snapshots then override).
/// </summary>
public sealed class AxeRollerEnemySyncHandler : EnemySyncHandler
{
    private const byte BitRolling = 1;
    private const byte BitHurting = 2;

    // AxeRollerBehaviour.Roller has a private setter and is set by OnStart, which a behaviour disabled
    // before its first frame never runs; the roll clip's events need it on followers.
    private static readonly MethodInfo BehaviourRollerSetter =
        AccessTools.PropertySetter(typeof(AxeRollerBehaviour), nameof(AxeRollerBehaviour.Roller));

    private AxeRollerEnemy _roller;
    private AxeRollerBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private bool _followerRolling;
    private bool _followerHurting;
    private EnemyShotTracker _shots;

    protected override void OnAttach()
    {
        _roller = Enemy as AxeRollerEnemy;
        if (_roller == null) return;
        _shots = new EnemyShotTracker(_roller);
        _behaviour = _roller.EnemyBehaviour as AxeRollerBehaviour;
        if (_behaviour == null) _behaviour = _roller.GetComponent<AxeRollerBehaviour>();
        EnsureBehaviourRoller();
    }

    private void EnsureBehaviourRoller()
    {
        if (_behaviour != null && _behaviour.Roller == null && BehaviourRollerSetter != null)
            BehaviourRollerSetter.Invoke(_behaviour, new object[] { _roller });
    }

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal override bool DisableExecutionOnline => true;

    internal bool IsFollowerCopy => !_isAuthority;
    internal AxeRollerEnemy Roller => _roller;

    private bool IsDead => _roller == null || _roller.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            if (_behaviour == null) return 0;
            byte state = 0;
            if (_behaviour.IsRolling) state |= BitRolling;
            if (_behaviour.IsHurting) state |= BitHurting;
            return state;
        }
    }

    internal override void OnSyncUpdate()
    {
        // The behaviour is a plain component that a late Start or Alive could turn back on.
        if (!_isAuthority && _behaviour != null && _behaviour.enabled) _behaviour.enabled = false;
    }

    internal override void SetAuthority(bool authority)
    {
        if (_roller == null || _behaviour == null) return;
        _isAuthority = authority;
        _shots?.ResetPairing();
        bool alive = !IsDead;
        _behaviour.enabled = authority && alive;
        if (_roller.Controller != null) _roller.Controller.enabled = authority && alive;
        if (authority) return;

        EnsureBehaviourRoller();
        _followerRolling = _behaviour.IsRolling;
        _followerHurting = false;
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
        if (_isAuthority || _roller == null || _behaviour == null || IsDead) return;

        bool hurting = (state & BitHurting) != 0;
        if (hurting && !_followerHurting && _roller.AnimatorInjector != null) _roller.AnimatorInjector.Damage();
        _followerHurting = hurting;

        bool rolling = (state & BitRolling) != 0;
        if (rolling == _followerRolling) return;
        _followerRolling = rolling;
        EnsureBehaviourRoller();
        // Vanilla AnticipateRoll raises ROLLING; the roll clip's StartMoving event calls Roll() here
        // too, which arms the melee and the trail (its input moves nothing: the controller is off).
        if (rolling)
        {
            if (_roller.AnimatorInjector != null) _roller.AnimatorInjector.Rolling(isRolling: true);
            if (_roller.Audio != null) _roller.Audio.PlayAnticipateRoll();
        }
        else
        {
            _behaviour.StopMovement();
        }
    }

    // Any copy: its launcher just threw this axe.
    internal void OnShotFired(Component projectile) => _shots?.OnLocalShot(projectile, _isAuthority);

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName) =>
        _shots?.ApplyRemote(op, index, _isAuthority);

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_roller == null || IsDead || _roller.AnimatorInjector == null) return false;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_roller.Status.Orientation != facing) _roller.SetOrientation(facing);
        _roller.IsAttacking = true;
        _roller.AnimatorInjector.Attack();
        return true;
    }

    /// <summary>
    /// Where this copy's axe lands. Authority: its target. Follower: the nearest player on the side
    /// it faces (its axe can only hurt the local Penitent, as the authority's hurts the host).
    /// </summary>
    internal Vector2 ResolveAim()
    {
        GameObject aim = null;
        if (_isAuthority)
        {
            if (_roller.Target != null && _roller.Target.activeInHierarchy) aim = _roller.Target;
        }
        else
        {
            aim = EnemyPlayerTargets.NearestPreferringFacing(_roller.transform.position, _roller.Status.Orientation);
        }
        if (aim == null && Core.Logic.Penitent != null) aim = Core.Logic.Penitent.gameObject;
        return aim != null ? (Vector2)aim.transform.position : (Vector2)_roller.transform.position;
    }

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
        // Vanilla AxeRoller.Damage for a hit the authority did not run itself.
        if (_roller.DamageEffect != null) _roller.DamageEffect.Blink(0f, 0.1f);
        if (_behaviour == null || _behaviour.Roller == null) return;
        GameObject attacker = NearestRemotePlayer();
        if (attacker != null) _behaviour.HitDisplacement(attacker.transform.position);
        _behaviour.RollIfCantSeePenitent();
    }

    // The report names no attacker position; the hit came from a remote player, most likely the nearest.
    private GameObject NearestRemotePlayer()
    {
        if (Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null) return null;
        GameObject nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player == null || !player.gameObject.activeInHierarchy) continue;
            float distance = Vector2.Distance(player.transform.position, _roller.transform.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = player.gameObject;
            }
        }
        return nearest;
    }

    internal override void ApplyDeath()
    {
        // Vanilla AxeRoller.Damage on death: damage collider off, DEATH (which also stops the roll);
        // the clip's event destroys it.
        if (_roller == null || _deathPlayed) return;
        _deathPlayed = true;
        EnsureBehaviourRoller();
        if (_behaviour != null) _behaviour.enabled = false;
        if (_roller.DamageCollider != null) _roller.DamageCollider.enabled = false;
        if (_roller.AnimatorInjector != null) _roller.AnimatorInjector.Death();
    }

    internal static AxeRollerEnemySyncHandler Find(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        AxeRollerEnemy roller = component.GetComponentInParent<AxeRollerEnemy>();
        return roller == null ? null : roller.GetComponent<AxeRollerEnemySyncHandler>();
    }
}

/// <summary>Authority: relays each throw (ATTACK) to followers as an EnemyAttack packet.</summary>
[HarmonyPatch(typeof(AxeRollerAnimatorInjector), nameof(AxeRollerAnimatorInjector.Attack))]
internal static class AxeRollerAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(AxeRollerAnimatorInjector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

/// <summary>
/// Online, vanilla always throws at the local Penitent. Throw at the handler's aim instead, with the
/// vanilla MaxProjectileDistance clamp.
/// </summary>
[HarmonyPatch(typeof(AxeRollerAttack), nameof(AxeRollerAttack.FireProjectile))]
internal static class AxeRollerAimPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AxeRollerAttack __instance)
    {
        AxeRollerEnemySyncHandler handler = AxeRollerEnemySyncHandler.Find(__instance);
        if (handler == null || handler.Roller == null || __instance.launcher == null) return true;

        Vector2 origin = __instance.transform.position;
        Vector2 target = handler.ResolveAim();
        if (Vector2.Distance(origin, target) > __instance.MaxProjectileDistance)
            target = origin + (target - origin).normalized * __instance.MaxProjectileDistance;
        handler.OnShotFired(__instance.launcher.Shoot(target));
        return false;
    }
}

/// <summary>
/// Followers: the hurt push is a transform tween and the roll-away a new roll; both come from the
/// authority (position snapshots, IsHurting and IsRolling).
/// </summary>
[HarmonyPatch(typeof(AxeRollerBehaviour), nameof(AxeRollerBehaviour.HitDisplacement))]
internal static class AxeRollerFollowerHitDisplacementPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AxeRollerBehaviour __instance)
    {
        AxeRollerEnemySyncHandler handler = AxeRollerEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

[HarmonyPatch(typeof(AxeRollerBehaviour), nameof(AxeRollerBehaviour.RollIfCantSeePenitent))]
internal static class AxeRollerFollowerRollAwayPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AxeRollerBehaviour __instance)
    {
        AxeRollerEnemySyncHandler handler = AxeRollerEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}
