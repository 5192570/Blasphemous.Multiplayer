using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.CrossCrawler;
using Gameplay.GameControllers.Enemies.CrossCrawler.Animator;
using Gameplay.GameControllers.Enemies.CrossCrawler.IA;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the cross crawler (<see cref="CrossCrawler"/>, prefab CrossCrawler / EN13).
///
/// Phase 1 host-puppet sync, the same shape as the Fool: the scene authority runs the vanilla
/// behaviour tree; followers keep it off and are posed from snapshots (walk/stop, facing through
/// the vanilla turn), replay each attack from the EnemyAttack packet (the attack clip's own event
/// hits the follower's local Penitent), blink on hits and play the vanilla death.
///
/// Its tree (prefab graph) is GetTarget → CanSeeTarget → Chase(target) / Attack / Idle, and
/// GetTarget returns Entity.Target, which EnemySync points at the committed (nearest) player.
/// The GetTarget node sits under a Filter limited to one run, so the tree's "target" variable keeps
/// the first target (the host) while DistanceToTarget follows Entity.Target live. User-observed: it
/// kept walking to the host and only hit a guest standing in its way. <see cref="CrossCrawlerChaseTargetPatch"/>
/// makes Chase use the live target.
/// CanSeeTarget's line of sight only succeeds when the linecast hits the "Penitent" layer, which a
/// remote puppet never has, so <see cref="CrossCrawlerRemoteSightPatch"/> repeats the same distance
/// and angle test for a puppet target and accepts a clear line instead.
///
/// Execution is disabled for this class while connected (<see cref="CrossCrawlerNoExecutionPatch"/>):
/// vanilla turns a killing heavy hit into a stun that spawns a finisher interaction and revives the
/// enemy at half life if unused. That chain is not synced (it was a long investigation for the
/// WheelCarrier), so online the killing hit simply kills. Offline is unchanged.
///
/// Vanilla traps avoided: CrossCrawler.EnemyAttack/EnemyFloorChecker/EnemyBumper/EnablePhysics and
/// CrossCrawlerBehaviour.Wander/Chase(Transform) throw NotImplementedException. The behaviour's own
/// Update (not EnemyBehaviour's EnableBehaviourOnLoad check) starts the tree, so followers disable
/// the component.
/// </summary>
public sealed class CrossCrawlerEnemySyncHandler : EnemySyncHandler
{
    private CrossCrawler _crawler;
    private CrossCrawlerBehaviour _behaviour;
    private bool _replayingRemoteAttack;

    protected override void OnAttach()
    {
        _crawler = Enemy as CrossCrawler;
        _behaviour = _crawler == null ? null : _crawler.GetComponent<CrossCrawlerBehaviour>();
    }

    internal override bool IsWalking => _crawler != null && _crawler.Input != null && Mathf.Abs(_crawler.Input.HorizontalInput) > 0.01f;
    internal override bool SyncHitOnDamage => false;
    internal override bool IsReplayingRemoteAttack => _replayingRemoteAttack;

    private bool IsDead => _crawler == null || _crawler.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        if (_crawler == null || _behaviour == null) return;

        if (!authority)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _crawler.Target = Core.Logic.Penitent.gameObject;
        }
        _behaviour.enabled = authority;

        // The behaviour's Update starts the tree only once (Awaken). A crawler that woke earlier and
        // was a follower in between would otherwise stay stopped. Guarded vanilla-side.
        if (authority && _behaviour.Awaken && !IsDead) _behaviour.StartBehaviour();
    }

    internal override void SetTarget(GameObject target)
    {
        if (_crawler != null && target != null) _crawler.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_crawler == null || IsDead) return;
        _crawler.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
        if (_crawler.AnimatorInyector == null) return;
        if (walking) _crawler.AnimatorInyector.Walk();
        else _crawler.AnimatorInyector.Stop();
    }

    private void Face(EntityOrientation orientation)
    {
        if (_behaviour == null || _crawler.Status.Orientation == orientation) return;
        // Vanilla turn: orientation without renderer flip, mirrored colliders, TURN clip.
        Vector3 side = orientation == EntityOrientation.Left ? Vector3.left : Vector3.right;
        _behaviour.LookAtTarget(_crawler.transform.position + side);
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_crawler == null || _crawler.AnimatorInyector == null || IsDead) return false;

        Face((EntityOrientation)orientation);
        _replayingRemoteAttack = true;
        try
        {
            _crawler.AnimatorInyector.Attack();
        }
        finally
        {
            _replayingRemoteAttack = false;
        }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_crawler == null || IsDead || _crawler.DamageEffect == null) return;
        _crawler.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_crawler == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (_crawler.DamageEffect != null) _crawler.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyDeath()
    {
        // Vanilla CrossCrawler.Damage on death: damage area off, then Behaviour.Death()
        // (stop movement and tree, stop walk audio, DEATH trigger).
        if (_crawler == null || _behaviour == null) return;
        if (_crawler.DamageArea != null && _crawler.DamageArea.DamageAreaCollider != null)
            _crawler.DamageArea.DamageAreaCollider.enabled = false;
        _behaviour.Death();
    }
}

/// <summary>Authority: forwards each native attack to followers as an EnemyAttack packet.</summary>
[HarmonyLib.HarmonyPatch(typeof(CrossCrawlerAnimatorInyector), nameof(CrossCrawlerAnimatorInyector.Attack))]
internal static class CrossCrawlerAttackSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(CrossCrawlerAnimatorInyector __instance)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return;
        CrossCrawler crawler = __instance.GetComponentInParent<CrossCrawler>();
        if (crawler == null) return;
        CrossCrawlerEnemySyncHandler handler = crawler.GetComponent<CrossCrawlerEnemySyncHandler>();
        if (handler == null || handler.IsReplayingRemoteAttack) return;
        EnemySync sync = crawler.GetComponent<EnemySync>();
        if (sync == null || !sync.IsAuthority) return;
        sync.NotifyNativeAttackStarted();
    }
}

/// <summary>
/// Remote players: same distance/angle test as vanilla CanSeeTarget for a puppet target, with a
/// line of sight that only has to be clear of the vanilla sight mask's other layers.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(CrossCrawlerBehaviour), nameof(CrossCrawlerBehaviour.CanSeeTarget))]
internal static class CrossCrawlerRemoteSightPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(CrossCrawlerBehaviour __instance, ref bool __result)
    {
        if (__result || __instance == null || !EnemySyncManager.IsConnected) return;
        Transform target = __instance.GetTarget();
        if (target == null || target.GetComponent<OtherPlayerScript>() == null) return;

        Vector2 eye = (Vector2)__instance.transform.position + __instance.sightOffset;
        Vector2 aim = (Vector2)target.position + __instance.sightOffset * 0.5f;
        if (Vector2.Distance(eye, target.position) > __instance.sightDistance) return;

        Vector2 delta = aim - eye;
        float angle = Mathf.Atan2(Mathf.Abs(delta.y), Mathf.Abs(delta.x)) * Mathf.Rad2Deg;
        if (angle > __instance.visionAngle) return;

        int penitentLayer = LayerMask.NameToLayer("Penitent");
        int mask = __instance.sightCollisionMask.value;
        if (penitentLayer >= 0) mask &= ~(1 << penitentLayer);
        if (Physics2D.Linecast(eye, aim, mask).collider != null) return;

        __result = true;
    }
}

/// <summary>
/// Online: Chase receives the target cached once by the tree (see handler summary); use the live
/// Entity.Target instead, so the crawler walks toward the player EnemySync chose.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(CrossCrawlerBehaviour), nameof(CrossCrawlerBehaviour.Chase), typeof(Vector3))]
internal static class CrossCrawlerChaseTargetPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static void Prefix(CrossCrawlerBehaviour __instance, ref Vector3 position)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return;
        Transform target = __instance.GetTarget();
        if (target != null) position = target.position;
    }
}

/// <summary>Online, a CrossCrawler is never executed: the killing hit kills (see handler summary).</summary>
[HarmonyLib.HarmonyPatch(typeof(Enemy), nameof(Enemy.Execution), typeof(Hit))]
internal static class CrossCrawlerNoExecutionPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(Enemy __instance, ref bool __result)
    {
        if (!(__instance is CrossCrawler) || !EnemySyncManager.IsConnected) return true;
        __result = false;
        return false;
    }
}
