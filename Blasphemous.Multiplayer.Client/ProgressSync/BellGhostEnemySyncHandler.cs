using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.BellGhost;
using Gameplay.GameControllers.Enemies.BellGhost.AI;
using Gameplay.GameControllers.Enemies.BellGhost.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using BellGhostEnemy = Gameplay.GameControllers.Enemies.BellGhost.BellGhost;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the floating wraith (<see cref="BellGhostEnemy"/>; BellGhostVariant_B / EV03,
/// the shooting one in Mercy Dreams, is the prefab this was written for).
///
/// The scene authority runs the vanilla tree: it fades in, floats near its target and shoots.
/// BellGhostBehaviour caches its first target, so Chase and Shoot are patched to use the committed
/// player. A follower's tree stays stopped and its behaviour update is skipped. It takes position and
/// facing from snapshots, visibility as SpecialState (0 shown, 1 faded out), and replays each attack
/// from the EnemyAttack packet: the clip's event fires a local projectile, which only damages its own
/// client's Penitent.
/// </summary>
public sealed class BellGhostEnemySyncHandler : EnemySyncHandler
{
    private const byte Shown = 0;
    private const byte Hidden = 1;
    private const float FadeTime = 0.3f;

    private BellGhostEnemy _ghost;
    private BellGhostBehaviour _behaviour;
    private Vector3 _spawnPosition;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;
    // The way the authority faced when the attack began; every copy picks the shot's aim from it.
    private EntityOrientation _shotFacing;

    protected override void OnAttach()
    {
        _ghost = Enemy as BellGhostEnemy;
        if (_ghost == null) return;
        _behaviour = _ghost.Behaviour != null ? _ghost.Behaviour : _ghost.GetComponent<BellGhostBehaviour>();
        _spawnPosition = _ghost.transform.position;
    }

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool BlockFollowerBehaviourStart => true;

    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _ghost == null || _ghost.Status.Dead;

    private SpriteRenderer FadingSprite =>
        _behaviour == null || _behaviour.AnimatorInyector == null ? null : _behaviour.AnimatorInyector.SpriteRenderer;

    internal override byte SpecialState
    {
        get
        {
            SpriteRenderer sprite = FadingSprite;
            return sprite != null && sprite.color.a <= 0.5f ? Hidden : Shown;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_ghost == null || _behaviour == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;

        if (!authority)
        {
            _behaviour.StopBehaviour();
            _behaviour.IsChasing = false;
            _behaviour.IsRamming = false;
            if (Core.Logic.Penitent != null) _ghost.Target = Core.Logic.Penitent.gameObject;
        }
        else if (wasFollower && !IsDead)
        {
            // BellGhost.OnUpdate restarts the tree itself once a target is in range.
            _behaviour.IsAwake = _behaviour.IsAppear;
            if (_behaviour.Origin == Vector3.zero) _behaviour.Origin = _spawnPosition;
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_ghost != null && target != null) _ghost.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_ghost == null || IsDead) return;
        _ghost.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
    }

    private void Face(EntityOrientation orientation)
    {
        if (_ghost.Status.Orientation == orientation || _behaviour == null) return;
        // As vanilla LookAtTarget: play the turn clip, whose exit flips the sprite.
        _behaviour.OnTurning?.Invoke();
        _ghost.SetOrientation(orientation, false);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead) return;
        SpriteRenderer sprite = FadingSprite;
        if (sprite == null) return;
        BellGhostAnimatorInyector animator = _behaviour.AnimatorInyector;
        bool show = state != Hidden;
        if (animator.IsFading || (sprite.color.a > 0.5f) == show) return;

        // Appear and Disappear also keep the floating sound right; both only fade when already set.
        if (show)
        {
            if (_behaviour.IsAppear) animator.Fade(1f, FadeTime);
            else _behaviour.Appear(FadeTime);
        }
        else
        {
            if (_behaviour.IsAppear) _behaviour.Disappear(FadeTime);
            else animator.Fade(0f, FadeTime);
        }
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_ghost == null || _behaviour == null || _behaviour.AnimatorInyector == null || IsDead) return false;
        Face((EntityOrientation)orientation);
        _shotFacing = (EntityOrientation)orientation;
        _replayingRemoteAttack = true;
        try
        {
            _behaviour.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    /// <summary>Who this copy's shot or ram aims at.</summary>
    internal Transform ResolveAim()
    {
        if (_ghost == null) return null;
        if (_isAuthority && _ghost.Target != null && _ghost.Target.activeInHierarchy) return _ghost.Target.transform;
        GameObject nearest = EnemyPlayerTargets.NearestPreferringFacing(_ghost.transform.position, _ghost.Status.Orientation);
        return nearest != null ? nearest.transform : null;
    }

    internal void RememberShotFacing()
    {
        if (_ghost != null && _isAuthority) _shotFacing = _ghost.Status.Orientation;
    }

    /// <summary>
    /// Who the projectile flies at. Every client fires its own, so all of them must choose alike:
    /// the nearest player on the side the authority faced. The committed target is known only to the
    /// authority, and with a player on each side the copies split.
    /// </summary>
    internal Transform ResolveShotAim()
    {
        if (_ghost == null) return null;
        GameObject nearest = EnemyPlayerTargets.NearestPreferringFacing(_ghost.transform.position, _shotFacing);
        return nearest != null ? nearest.transform : null;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_ghost == null || IsDead) return;
        if (_ghost.ColorFlash != null) _ghost.ColorFlash.TriggerColorFlash();
        if (_ghost.Animator != null) _ghost.Animator.SetTrigger("HURT");
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death clip turns the colliders off again and destroys the object.
        if (_ghost == null || _behaviour == null || _deathPlayed) return;
        _deathPlayed = true;
        _behaviour.StopBehaviour();
        if (_ghost.AttackArea != null && _ghost.AttackArea.WeaponCollider != null)
            _ghost.AttackArea.WeaponCollider.enabled = false;
        if (_ghost.EntityDamageArea != null && _ghost.EntityDamageArea.DamageAreaCollider != null)
            _ghost.EntityDamageArea.DamageAreaCollider.enabled = false;
        Animator animator = _ghost.Animator;
        if (animator != null) animator.SetTrigger("DEATH");
        if (_ghost.Audio != null) _ghost.Audio.Death();
    }

    internal static BellGhostEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        BellGhostEnemy ghost = component.GetComponentInParent<BellGhostEnemy>();
        return ghost == null ? null : ghost.GetComponent<BellGhostEnemySyncHandler>();
    }
}

/// <summary>Authority: forwards each native attack to followers as an EnemyAttack packet.</summary>
[HarmonyPatch(typeof(BellGhostAnimatorInyector), nameof(BellGhostAnimatorInyector.Attack))]
internal static class BellGhostAttackSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(BellGhostAnimatorInyector __instance)
    {
        BellGhostEnemySyncHandler.Of(__instance)?.RememberShotFacing();
        EnemyAttackRelay.NotifyIfAuthority(__instance);
    }
}

/// <summary>A follower's copy is moved and turned by snapshots only.</summary>
[HarmonyPatch(typeof(BellGhostBehaviour), nameof(BellGhostBehaviour.OnUpdate))]
internal static class BellGhostFollowerUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(BellGhostBehaviour __instance)
    {
        BellGhostEnemySyncHandler handler = BellGhostEnemySyncHandler.Of(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>Vanilla keeps chasing and aiming at the first target it saw (the private _target).</summary>
[HarmonyPatch]
internal static class BellGhostLiveTargetPatch
{
    private static readonly AccessTools.FieldRef<BellGhostBehaviour, Transform> CachedTarget =
        AccessTools.FieldRefAccess<BellGhostBehaviour, Transform>("_target");

    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(BellGhostBehaviour), nameof(BellGhostBehaviour.Chase));
        yield return AccessTools.Method(typeof(BellGhostBehaviour), nameof(BellGhostBehaviour.Attack));
        yield return AccessTools.Method(typeof(BellGhostBehaviour), nameof(BellGhostBehaviour.Ramming));
        // Runs during the shot clip; without this it follows a player who has just left the room.
        yield return AccessTools.Method(typeof(BellGhostBehaviour), "MoveWhileAttacking");
    }

    [HarmonyPrefix]
    private static void Prefix(BellGhostBehaviour __instance)
    {
        BellGhostEnemySyncHandler handler = BellGhostEnemySyncHandler.Of(__instance);
        if (handler == null) return;
        Transform aim = handler.ResolveAim();
        if (aim != null) CachedTarget(__instance) = aim;
    }
}

[HarmonyPatch(typeof(BellGhostBehaviour), nameof(BellGhostBehaviour.Shoot))]
internal static class BellGhostShotAimPatch
{
    private static readonly AccessTools.FieldRef<BellGhostBehaviour, Transform> CachedTarget =
        AccessTools.FieldRefAccess<BellGhostBehaviour, Transform>("_target");

    [HarmonyPrefix]
    private static void Prefix(BellGhostBehaviour __instance)
    {
        Transform aim = BellGhostEnemySyncHandler.Of(__instance)?.ResolveShotAim();
        if (aim != null) CachedTarget(__instance) = aim;
    }
}

/// <summary>Vanilla turns the ghost toward the local Penitent when the shot clip ends.</summary>
[HarmonyPatch(typeof(BellGhostVariantBAttackBehaviour), nameof(BellGhostVariantBAttackBehaviour.OnStateExit))]
internal static class BellGhostAttackExitPatch
{
    [HarmonyPrefix]
    private static bool Prefix(BellGhostVariantBAttackBehaviour __instance, Animator animator)
    {
        BellGhostEnemySyncHandler handler = BellGhostEnemySyncHandler.Of(animator);
        if (handler == null) return true;

        BellGhostEnemy ghost = animator.GetComponentInParent<BellGhostEnemy>();
        ghost.IsAttacking = false;
        if (!handler.IsFollowerCopy && ghost.Behaviour != null && ghost.Target != null)
            ghost.Behaviour.LookAtTarget(ghost.Target.transform.position);
        return false;
    }
}
