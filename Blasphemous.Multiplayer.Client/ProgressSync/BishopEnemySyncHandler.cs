using System.Reflection;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Generic;
using Gameplay.GameControllers.Enemies.Bishop;
using Gameplay.GameControllers.Enemies.Bishop.AI;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the bishop (<see cref="Bishop"/>, prefab Bishop / EN14).
///
/// The scene authority runs the vanilla tree (BishopBT): while PlayerHeard or PlayerSeen, look at
/// Enemy.Target and chase it, or stop and attack within MinDistanceToTarget; otherwise wander and
/// turn. Target and DistanceToTarget are bound live to the Bishop, so the committed player is used
/// as is. PlayerHeard/PlayerSeen come only from the local Penitent's collider in the sensors, so the
/// authority also drives them from puppets in the same sensors (<see cref="EnemyRemotePerception"/>,
/// the WaxCrawler's helper).
///
/// Followers keep the tree stopped (<see cref="BlockFollowerBehaviourStart"/>: vanilla restarts it
/// after every hurt clip and when the controller is re-enabled in range) but keep the behaviour
/// component on, since its methods need the Bishop reference its OnStart sets. They take position
/// from snapshots, the CHASING bool from the snapshot's walking flag, and turn through the vanilla
/// TURN clip, which flips the facing itself when it starts, so the follower only requests it from a
/// state that has a TURN transition. Attacks replay from the EnemyAttack packet; the clip's
/// SpearAttack event hits the follower's local Penitent.
///
/// The authority calls Attack() on every tree tick in range, so the attack is relayed when the
/// Attack state is entered (<see cref="BishopAttackStateSyncPatch"/>), not per call. Hits play
/// HURT; the knock-back tween runs on the authority only (towards the side away from the nearest
/// remote player for a remote hit) and reaches followers through snapshots. Online, execution is
/// disabled until the execution chain is synced.
/// </summary>
public sealed class BishopEnemySyncHandler : EnemySyncHandler
{
    private static readonly int ChasingHash = Animator.StringToHash("CHASING");

    // BishopBehaviour.Bishop has a private setter; non-public members go through reflection.
    private static readonly MethodInfo BehaviourBishopSetter =
        AccessTools.PropertySetter(typeof(BishopBehaviour), nameof(BishopBehaviour.Bishop));

    private readonly EnemyRemotePerception _perception = new EnemyRemotePerception();
    private Bishop _bishop;
    private BishopBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _bishop = Enemy as Bishop;
        if (_bishop == null) return;
        _behaviour = _bishop.EnemyBehaviour as BishopBehaviour;
        if (_behaviour == null) _behaviour = _bishop.GetComponent<BishopBehaviour>();
        // Set by OnStart, which may not have run yet; StopMovement, TurnAround and Damage need it.
        if (_behaviour != null && _behaviour.Bishop == null && BehaviourBishopSetter != null)
            BehaviourBishopSetter.Invoke(_behaviour, new object[] { _bishop });
    }

    internal override bool IsWalking
    {
        get
        {
            Animator animator = _bishop == null ? null : _bishop.Animator;
            return animator != null && animator.GetBool(ChasingHash);
        }
    }

    // Hurt is an animator trigger, not EntityStates.Hurt, so followers need the hit cue.
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;
    internal override bool BlockFollowerBehaviourStart => true;

    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _bishop == null || _bishop.Status.Dead;

    internal override void OnSyncUpdate()
    {
        // Authority, online: puppets in the hearing/visual sensors wake the tree like the Penitent.
        if (!_isAuthority || _behaviour == null || IsDead || !EnemySyncManager.IsConnected) return;
        _perception.DrivePerception(_behaviour, out bool _, out bool _, out bool _);
    }

    internal override void SetAuthority(bool authority)
    {
        if (_bishop == null || _behaviour == null) return;
        _isAuthority = authority;

        if (!authority)
        {
            _perception.ClearMirrors();
            _behaviour.StopBehaviour();
            if (_behaviour.Bishop != null) _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _bishop.Target = Core.Logic.Penitent.gameObject;
            return;
        }

        // Vanilla starts the tree on enable and when the controller is re-enabled in range; a copy
        // that was a follower meanwhile restarts it here (paused when out of range, as vanilla).
        if (!IsDead && _bishop.Controller != null && _bishop.Controller.enabled) _behaviour.StartBehaviour();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_bishop != null && target != null) _bishop.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_bishop == null || IsDead) return;
        _bishop.entityCurrentState = (EntityStates)state;
        Animator animator = _bishop.Animator;
        if (animator == null) return;
        // Set directly: BishopAnimatorInyector.Chasing also resets ATTACK, which could drop a replay.
        if (animator.GetBool(ChasingHash) != walking) animator.SetBool(ChasingHash, walking);
        TurnToward((EntityOrientation)orientation, animator);
    }

    // BishopTurnBehaviour flips the orientation when the TURN clip starts and the sprite when it ends.
    // Only Idle and Chasing have a TURN transition; a trigger set elsewhere would wait and turn late.
    private void TurnToward(EntityOrientation orientation, Animator animator)
    {
        if (_bishop.Status.Orientation == orientation || _behaviour == null || _behaviour.TurningAround) return;
        if (_bishop.AnimatorInyector == null || animator.IsInTransition(0)) return;
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        if (!info.IsName("Idle") && !info.IsName("Chasing")) return;
        _bishop.AnimatorInyector.TurnAround();
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_bishop == null || _bishop.AnimatorInyector == null || IsDead) return false;

        // The authority attacks only once it faces its target; a follower that has not turned yet snaps.
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_bishop.Status.Orientation != facing && (_behaviour == null || !_behaviour.TurningAround))
            _bishop.SetOrientation(facing);

        _replayingRemoteAttack = true;
        try
        {
            _bishop.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_bishop == null || IsDead) return;
        if (_bishop.AnimatorInyector != null) _bishop.AnimatorInyector.Damage();
        if (_bishop.DamageEffect != null) _bishop.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_bishop == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }

        // Vanilla Bishop.Damage for a hit the authority did not run itself: pause the tree, stop,
        // HURT (its clip's exit restarts the tree), blink and the knock-back away from the attacker.
        if (_behaviour != null && _behaviour.Bishop != null) _behaviour.Damage();
        if (_bishop.DamageEffect != null) _bishop.DamageEffect.Blink(0f, 0.1f);
        GameObject attacker = NearestRemotePlayer();
        if (_behaviour != null && _behaviour.Bishop != null && attacker != null)
            _behaviour.HitDisplacement(attacker.transform.position);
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
            float distance = Vector2.Distance(player.transform.position, _bishop.transform.position);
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
        // Vanilla: a killing hit plays the Death clip directly (its exit destroys the Bishop) and
        // OnDeath stops the behaviour. Play restarts the clip, so it runs once.
        if (_bishop == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_behaviour != null)
        {
            _behaviour.StopBehaviour();
            if (_behaviour.Bishop != null) _behaviour.StopMovement();
        }
        if (_bishop.DamageArea != null && _bishop.DamageArea.DamageAreaCollider != null)
            _bishop.DamageArea.DamageAreaCollider.enabled = false;
        if (_bishop.AnimatorInyector != null) _bishop.AnimatorInyector.Death();
    }

    /// <summary>Vanilla Damage already played the death on a local killing hit.</summary>
    internal void NoteNativeDeath() => _deathPlayed = true;
}

/// <summary>
/// Authority: relays one EnemyAttack packet per Attack state entry. BishopBehaviour.Attack runs on
/// every tree tick in range and re-sets the trigger each time, so hooking it would flood packets.
/// </summary>
[HarmonyPatch(typeof(GenericEnemyAttackBehaviour), nameof(GenericEnemyAttackBehaviour.OnStateEnter),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class BishopAttackStateSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(Animator animator)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return;
        BishopEnemySyncHandler handler = animator.GetComponentInParent<BishopEnemySyncHandler>();
        if (handler != null) EnemyAttackRelay.NotifyIfAuthority(handler);
    }
}

/// <summary>A local killing hit runs vanilla Damage, which plays the death itself.</summary>
[HarmonyPatch(typeof(Bishop), nameof(Bishop.Damage), new[] { typeof(Hit) })]
internal static class BishopNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(Bishop __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        BishopEnemySyncHandler handler = __instance.GetComponent<BishopEnemySyncHandler>();
        if (handler != null) handler.NoteNativeDeath();
    }
}

/// <summary>
/// The hit knock-back is a transform tween. On a follower it would fight the snapshot position,
/// which already carries the authority's knock-back.
/// </summary>
[HarmonyPatch(typeof(BishopBehaviour), nameof(BishopBehaviour.HitDisplacement))]
internal static class BishopFollowerDisplacementPatch
{
    [HarmonyPrefix]
    private static bool Prefix(BishopBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null) return true;
        BishopEnemySyncHandler handler = __instance.GetComponent<BishopEnemySyncHandler>();
        return handler == null || !handler.IsFollowerCopy;
    }
}
