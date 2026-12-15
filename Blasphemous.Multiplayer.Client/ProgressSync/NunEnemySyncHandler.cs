using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Nun;
using Gameplay.GameControllers.Enemies.Nun;
using Gameplay.GameControllers.Enemies.Nun.Animator;
using Gameplay.GameControllers.Enemies.Nun.IA;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Nun (<see cref="Nun"/>, prefab Nun / EN12).
///
/// Same shape as the cross crawler: the scene authority runs the vanilla behaviour tree; followers
/// keep the behaviour component off and are posed from snapshots (walk/stop, facing through the
/// vanilla turn), replay each attack from the EnemyAttack packet (the attack area follows the
/// clip's root motion and hits the follower's local Penitent), blink on hits and play the vanilla
/// death, whose clip destroys the object.
///
/// Its tree (NunBehaviourTree) caches GetTarget once and passes it to Chase(Vector3), so
/// <see cref="EnemyLiveChaseTargetPatch"/> makes the chase follow the committed player. Its other
/// checks (DistanceToTarget, TargetCanBeVisible) already read Entity.Target live.
/// The attack clip's exit turns the Nun toward the local Penitent (NunAttackBehaviour); online
/// <see cref="NunAttackExitTargetPatch"/> turns the authority toward its committed target instead
/// and leaves a follower's facing to the snapshots.
///
/// There is no hurt animation (a blink), so non-lethal hits are broadcast for the blink. Online,
/// execution is disabled until the execution chain is synced.
/// </summary>
public sealed class NunEnemySyncHandler : EnemySyncHandler
{
    private Nun _nun;
    private NunBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _replayingRemoteAttack;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _nun = Enemy as Nun;
        if (_nun == null) return;
        _behaviour = _nun.Behaviour != null ? _nun.Behaviour : _nun.GetComponent<NunBehaviour>();
    }

    internal override bool IsWalking => _nun != null && _nun.Input != null && Mathf.Abs(_nun.Input.HorizontalInput) > 0.01f;
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;
    internal override bool DisableExecutionOnline => true;

    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _nun == null || _nun.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_nun == null || _behaviour == null) return;
        _isAuthority = authority;

        if (!authority)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _nun.Target = Core.Logic.Penitent.gameObject;
        }
        // NunBehaviour.OnUpdate starts the tree once in range (Awaken), so a follower turns the
        // component off.
        _behaviour.enabled = authority;

        // A Nun that woke earlier and was a follower in between would otherwise stay stopped.
        if (authority && _behaviour.Awaken && !IsDead) _behaviour.StartBehaviour();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_nun != null && target != null) _nun.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_nun == null || IsDead) return;
        _nun.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
        if (_nun.AnimatorInyector == null) return;
        if (walking) _nun.AnimatorInyector.Walk();
        else _nun.AnimatorInyector.Stop();
    }

    private void Face(EntityOrientation orientation)
    {
        if (_behaviour == null || _nun.Status.Orientation == orientation) return;
        // Vanilla turn: orientation without renderer flip and the TURN clip, whose exit flips it.
        Vector3 side = orientation == EntityOrientation.Left ? Vector3.left : Vector3.right;
        _behaviour.LookAtTarget(_nun.transform.position + side);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_nun == null || _nun.AnimatorInyector == null || IsDead) return false;

        Face((EntityOrientation)orientation);
        _replayingRemoteAttack = true;
        try
        {
            _nun.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_nun == null || IsDead || _nun.DamageEffect == null) return;
        _nun.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_nun == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_nun.DamageEffect != null) _nun.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyDeath()
    {
        // Vanilla Nun.Damage on death: damage area off, then Behaviour.Death() (stop the tree,
        // DEATH trigger, stop walking, attack area off). The death clip's exit destroys the Nun.
        if (_nun == null || _behaviour == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_nun.DamageArea != null && _nun.DamageArea.DamageAreaCollider != null)
            _nun.DamageArea.DamageAreaCollider.enabled = false;
        _behaviour.Death();
    }
}

/// <summary>Authority: forwards each native attack to followers as an EnemyAttack packet.</summary>
[HarmonyLib.HarmonyPatch(typeof(NunAnimatorInyector), nameof(NunAnimatorInyector.Attack))]
internal static class NunAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(NunAnimatorInyector __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

/// <summary>
/// Vanilla turns the Nun toward the local Penitent when an attack clip ends. Online that is the
/// wrong player for the authority (it then turns back to its committed target) and on a follower
/// it fights the snapshot facing. The rest of the vanilla exit is kept.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(NunAttackBehaviour), nameof(NunAttackBehaviour.OnStateExit),
    new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) })]
internal static class NunAttackExitTargetPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(NunAttackBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null || __instance.Nun == null) return true;
        Nun nun = __instance.Nun;
        NunEnemySyncHandler handler = nun.GetComponent<NunEnemySyncHandler>();
        if (handler == null) return true;

        nun.IsAttacking = false;
        if (!handler.IsFollowerCopy && nun.Behaviour != null && nun.Target != null)
            nun.Behaviour.LookAtTarget(nun.Target.transform.position);
        if (nun.Audio != null) nun.Audio.StopAttack();
        return false;
    }
}
