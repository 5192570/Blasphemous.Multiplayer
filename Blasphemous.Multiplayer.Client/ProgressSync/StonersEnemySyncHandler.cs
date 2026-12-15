using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Stoners.AI;
using Gameplay.GameControllers.Enemies.Stoners.Animator;
using Gameplay.GameControllers.Enemies.Stoners.Attack;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using StonersEnemy = Gameplay.GameControllers.Enemies.Stoners.Stoners;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the stone thrower (<see cref="StonersEnemy"/>, prefab Stoners / EN05).
///
/// Phase 1 is host-puppet sync: the scene authority runs the vanilla behaviour tree and
/// followers keep it stopped. The stone thrower never moves; what followers mirror is:
/// - Buried (0) / Raised (1) through the snapshot special-state byte. Raising replays the
///   vanilla <see cref="StonerAnimatorInyector.Raise"/>, which also enables the damage area.
/// - Each throw through the existing EnemyAttack packet: the follower replays the native
///   ATTACK trigger, so its own animation events throw a local rock.
/// - Facing through snapshots, hurt and death through the generic damage/death paths.
///
/// Rocks are local physics on every client and only ever damage that client's own Penitent
/// (vanilla StonersRock checks the "Penitent" tag). While connected, each throw aims at a
/// player chosen here instead of the vanilla visual-sensor entity: the committed target on
/// the authority, the nearest player on a follower.
///
/// Known phase 1 limit: the vanilla tree wakes and throws from NodeCanvas trigger checks on
/// the hearing/vision sensors, which only the authority's own Penitent can trip. A remote
/// player alone near the stone thrower does not raise it.
///
/// Vanilla traps avoided: StonerBehaviour.Wander/Chase/Damage/StopMovement and
/// Stoners.EnemyFloorChecker/EnemyBumper/EnablePhysics all throw NotImplementedException.
/// Stoners.OnUpdate restarts the tree while in range when DisableBehaviourWhenInvisible is
/// set, so followers clear that flag (restored on authority).
/// </summary>
public sealed class StonersEnemySyncHandler : EnemySyncHandler
{
    private const byte PresentationBuried = 0;
    private const byte PresentationRaised = 1;
    private const byte PresentationUnknown = 255;

    private StonersEnemy _stoners;
    private StonerBehaviour _behaviour;
    private bool _isAuthority;
    private bool _replayingRemoteAttack;
    private byte _appliedPresentationState = PresentationUnknown;
    private bool _vanillaDisableWhenInvisible;
    private GameObject _target;

    protected override void OnAttach()
    {
        _stoners = Enemy as StonersEnemy;
        _behaviour = _stoners == null ? null : _stoners.GetComponentInChildren<StonerBehaviour>();
        _vanillaDisableWhenInvisible = _stoners != null && _stoners.DisableBehaviourWhenInvisible;
        _appliedPresentationState = PresentationUnknown;
    }

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => false;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;

    private bool IsRaised => _behaviour != null && _behaviour.IsRaised;
    private bool IsDead => _stoners == null || _stoners.Status.Dead;

    internal override byte SpecialState => IsRaised ? PresentationRaised : PresentationBuried;

    internal override void OnAuthorityContextChanged(string reason)
    {
        _appliedPresentationState = PresentationUnknown;
    }

    internal override void SetAuthority(bool authority)
    {
        if (_stoners == null || _behaviour == null) return;

        _isAuthority = authority;
        _appliedPresentationState = PresentationUnknown;
        _behaviour.EnableBehaviourOnLoad = authority;
        _stoners.DisableBehaviourWhenInvisible = authority && _vanillaDisableWhenInvisible;
        if (!authority) _behaviour.StopBehaviour();
        _behaviour.enabled = authority;

        // A former follower's tree was stopped above; nothing in vanilla restarts it unless
        // DisableBehaviourWhenInvisible is set. Guarded vanilla-side (no-op when running).
        if (authority && !IsDead) _behaviour.StartBehaviour();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_stoners == null || target == null) return;
        _target = target;
        _stoners.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_stoners == null || IsDead) return;
        _stoners.entityCurrentState = (EntityStates)state;
        // Before rising, the raise clip sets facing itself; only a raised stone thrower turns.
        if (IsRaised) Face((EntityOrientation)orientation);
    }

    private void Face(EntityOrientation orientation)
    {
        if (_stoners.Status.Orientation == orientation) return;
        // Same calls as StonerBehaviour.LookAtTarget: no renderer flip, the FLIP state turns it.
        _stoners.SetOrientation(orientation, allowFlipRenderer: false);
        if (_stoners.AnimatorInyector != null) _stoners.AnimatorInyector.AllowOrientation(allow: true);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_stoners == null || _behaviour == null || IsDead || state > PresentationRaised) return;

        bool changed = state != _appliedPresentationState;
        _appliedPresentationState = state;
        if (!changed || state != PresentationRaised || IsRaised || _stoners.AnimatorInyector == null) return;

        // IsRaised first: the raise state behaviour freezes the animator while it is false.
        // Raise() picks RisingLeft/RisingRight from the target side, so point it at the
        // authority's facing (the snapshot orientation applied just before this call).
        _behaviour.IsRaised = true;
        Vector3 side = _stoners.Status.Orientation == EntityOrientation.Left ? Vector3.left : Vector3.right;
        _stoners.AnimatorInyector.Raise(_stoners.transform.position + side);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_stoners == null || _stoners.AnimatorInyector == null || IsDead || !IsRaised) return false;

        Face((EntityOrientation)orientation);
        _replayingRemoteAttack = true;
        try
        {
            _stoners.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    /// <summary>
    /// Where this client's next rock should land, or null to keep vanilla aiming.
    /// Authority: the committed target. Follower: the nearest player it can see locally.
    /// </summary>
    internal Vector3? ResolveAimPosition()
    {
        if (_stoners == null) return null;
        if (_isAuthority)
        {
            if (_target != null && _target.activeInHierarchy) return _target.transform.position;
            return null;
        }

        Vector3 origin = _stoners.transform.position;
        GameObject best = Core.Logic.Penitent != null ? Core.Logic.Penitent.gameObject : null;
        float bestDistance = best != null ? Vector2.Distance(origin, best.transform.position) : float.MaxValue;
        if (Main.Multiplayer != null && Main.Multiplayer.OtherPlayerManager != null)
        {
            foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
            {
                if (player == null || !player.gameObject.activeInHierarchy) continue;
                float distance = Vector2.Distance(origin, player.transform.position);
                if (distance >= bestDistance) continue;
                best = player.gameObject;
                bestDistance = distance;
            }
        }
        return best == null ? (Vector3?)null : best.transform.position;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_stoners == null || IsDead || !IsRaised || _stoners.AnimatorInyector == null) return;
        _stoners.AnimatorInyector.Hurt();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_stoners == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (!IsRaised || _stoners.AnimatorInyector == null) return;
        _stoners.AnimatorInyector.Hurt();
        if (_stoners.Audio != null) _stoners.Audio.Damage();
    }

    internal override void ApplyDeath()
    {
        if (_stoners == null || _stoners.AnimatorInyector == null) return;
        Animator animator = _stoners.AnimatorInyector.EntityAnimator;
        if (animator == null) return;

        // Vanilla reaches the death clip from the hurt state (StonersHurtBehaviour plays
        // DeathLeft/DeathRight once Status.Dead). Play it directly: its animation event
        // spawns the grave and destroys the object, exactly as on the authority.
        if (_behaviour != null) _behaviour.IsRaised = true;
        animator.speed = 1f;
        animator.Play(_stoners.Status.Orientation == EntityOrientation.Left ? "DeathLeft" : "DeathRight", 0, 0f);
        if (_stoners.Audio != null) _stoners.Audio.Death();
    }
}

/// <summary>Authority: forwards each native throw to followers as an EnemyAttack packet.</summary>
[HarmonyLib.HarmonyPatch(typeof(StonerAnimatorInyector), nameof(StonerAnimatorInyector.Attack))]
internal static class StonersAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(StonerAnimatorInyector __instance)
    {
        if (__instance == null || !StonersAimPatch.IsConnected) return;
        StonersEnemy stoners = __instance.GetComponentInParent<StonersEnemy>();
        if (stoners == null) return;
        StonersEnemySyncHandler handler = stoners.GetComponent<StonersEnemySyncHandler>();
        if (handler == null || handler.IsReplayingRemoteAttack) return;
        EnemySync sync = stoners.GetComponent<EnemySync>();
        if (sync == null || !sync.IsAuthority) return;
        sync.NotifyNativeAttackStarted();
    }
}

/// <summary>
/// While connected, aims each throw at the handler's chosen player instead of the vanilla
/// visual-sensor entity, which can only ever be this client's own Penitent. Offline, vanilla.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(StonersAttack), nameof(StonersAttack.SetBullsEyeWhenThrow))]
internal static class StonersAimPatch
{
    internal static bool IsConnected =>
        Main.Multiplayer != null && Main.Multiplayer.NetworkManager != null && Main.Multiplayer.NetworkManager.IsConnected;

    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(StonersAttack __instance)
    {
        if (__instance == null || !IsConnected) return true;
        StonersEnemy stoners = __instance.GetComponentInParent<StonersEnemy>();
        StonersEnemySyncHandler handler = stoners == null ? null : stoners.GetComponent<StonersEnemySyncHandler>();
        Vector3? aim = handler == null ? null : handler.ResolveAimPosition();
        if (aim == null) return true;

        __instance.BullsEyePos = new Vector2(aim.Value.x, aim.Value.y);
        // ThrowRock only measures distance (lob vs straight throw) when EntityTarget is set.
        if (__instance.EntityTarget == null && Core.Logic.Penitent != null)
            __instance.EntityTarget = Core.Logic.Penitent;
        return false;
    }
}
