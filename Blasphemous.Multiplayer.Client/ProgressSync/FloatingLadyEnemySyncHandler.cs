using Framework.FrameworkCore;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.MeltedLady;
using Gameplay.GameControllers.Enemies.MeltedLady;
using Gameplay.GameControllers.Enemies.MeltedLady.IA;
using Gameplay.GameControllers.Enemies.MeltedLady.Animator;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using MeltedLadyEnemy = Gameplay.GameControllers.Enemies.MeltedLady.MeltedLady;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the floating ladies (<see cref="FloatingLady"/>: MeltedLady EV/EN27 and
/// InkLady EV18): they teleport between the room's teleport points and shoot.
///
/// The authority runs vanilla. A follower's state machine, teleports and chained attacks are
/// skipped: it takes position and facing from snapshots, whether it is teleported out as
/// SpecialState, and replays each attack at the nearest player on the side it faces. Each copy's
/// shot or beam hurts only its own Penitent.
/// </summary>
public sealed class FloatingLadyEnemySyncHandler : EnemySyncHandler
{
    private const byte Present = 0;
    private const byte Away = 1;
    private static readonly int HurtTrigger = Animator.StringToHash("HURT");
    private static readonly int AttackTrigger = Animator.StringToHash("ATTACK");
    private static readonly int FiringBool = Animator.StringToHash("FIRING");

    private FloatingLady _lady;
    private bool _isAuthority = true;
    private bool _replaying;
    private bool _deathPlayed;
    private byte _mirrored = Present;

    protected override void OnAttach() => _lady = Enemy as FloatingLady;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal override bool IsReplayingRemoteAttack => _replaying;
    internal bool IsAuthority => _isAuthority;
    // Set by the teleport clip triggers on the authority.
    internal bool IsAway { get; set; }

    private bool IsDead => _lady == null || _lady.Status.Dead;

    internal override byte SpecialState => IsAway ? Away : Present;

    internal override void SetAuthority(bool authority)
    {
        if (_lady == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        if (authority && !IsDead && _lady.StateMachine != null) _lady.StateMachine.enabled = true;
        if (!authority)
        {
            if (_lady.Behaviour != null) _lady.Behaviour.StopAllCoroutines();
            // The attack state teleports on its own timer.
            if (_lady.StateMachine != null) _lady.StateMachine.enabled = false;
            // A teleport cut short here still shows as away, so the next state brings it back.
            _mirrored = IsAway ? Away : Present;
        }
        else if (wasFollower && !IsDead && _mirrored == Away)
        {
            // Taking over mid-teleport: come back where it is.
            Show(true);
            _mirrored = Present;
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_lady != null && target != null) _lady.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _lady.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_lady.Status.Orientation != facing) _lady.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || state == _mirrored) return;
        _mirrored = state;
        Show(state != Away);
    }

    private void Show(bool present)
    {
        IsAway = !present;
        if (_lady.AnimatorInyector != null)
        {
            if (present) _lady.AnimatorInyector.TeleportIn();
            else _lady.AnimatorInyector.TeleportOut();
        }
        if (_lady.DamageArea != null && _lady.DamageArea.DamageAreaCollider != null)
            _lady.DamageArea.DamageAreaCollider.enabled = present;
        _lady.DamageByContact = present;
    }

    internal override bool ApplyRemoteAttack(byte orientation)
    {
        if (_isAuthority || IsDead || _lady.AnimatorInyector == null) return false;
        GameObject aim = EnemyPlayerTargets.NearestPreferringFacing(_lady.transform.position, (EntityOrientation)orientation);
        if (aim != null) _lady.Target = aim;
        _replaying = true;
        try { _lady.AnimatorInyector.Attack(); }
        finally { _replaying = false; }
        return true;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        if (_lady.ColorFlash != null) _lady.ColorFlash.TriggerColorFlash();
        if (_lady.AnimatorInyector != null) _lady.AnimatorInyector.Hurt();
        if (_lady is MeltedLadyEnemy && _lady.Audio != null) _lady.Audio.Hurt();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death clip's event deactivates the object.
        if (_lady == null || _deathPlayed || _lady.AnimatorInyector == null) return;
        _deathPlayed = true;
        if (_lady.Behaviour != null) _lady.Behaviour.StopAllCoroutines();
        if (_lady.DamageArea != null && _lady.DamageArea.DamageAreaCollider != null)
            _lady.DamageArea.DamageAreaCollider.enabled = false;
        if (_lady.Animator != null)
        {
            _lady.Animator.ResetTrigger(HurtTrigger);
            _lady.Animator.ResetTrigger(AttackTrigger);
        }
        _lady.AnimatorInyector.Death();
        if (_lady is InkLady ink)
        {
            if (ink.Attack != null) ink.Attack.Clear();
            if (_lady.Animator != null) _lady.Animator.SetBool(FiringBool, false);
        }
    }

    internal void NoteNativeDeath() => _deathPlayed = true;

    internal static FloatingLadyEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        return component.GetComponentInParent<FloatingLadyEnemySyncHandler>();
    }

    internal static bool IsFollower(Component component)
    {
        FloatingLadyEnemySyncHandler handler = Of(component);
        return handler != null && !handler.IsAuthority;
    }
}

/// <summary>A follower decides nothing: no state switching, teleporting, recoil or hurt teleport.</summary>
[HarmonyPatch]
internal static class FloatingLadyFollowerBehaviourPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MeltedLadyBehaviour), "Update");
        yield return AccessTools.Method(typeof(MeltedLadyBehaviour), "TeleportToTarget");
        yield return AccessTools.Method(typeof(MeltedLadyBehaviour), "OnDamaged");
        yield return AccessTools.Method(typeof(MeltedLadyAnimatorInyector), "Recoil");
    }

    [HarmonyPrefix]
    private static bool Prefix(Component __instance) => !FloatingLadyEnemySyncHandler.IsFollower(__instance);
}

/// <summary>The idle clips chain further attacks; a follower only attacks when told to.</summary>
[HarmonyPatch]
internal static class FloatingLadyFollowerIdlePatch
{
    // StateMachineBehaviour has two OnStateEnter overloads, so the parameters must be named
    private static readonly System.Type[] StateArguments = new[] { typeof(Animator), typeof(AnimatorStateInfo), typeof(int) };

    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MeltedLadyIdleBehaviour), "OnStateEnter", StateArguments);
        yield return AccessTools.Method(typeof(InkLadyIdleBehaviour), "OnStateEnter", StateArguments);
    }

    [HarmonyPrefix]
    private static bool Prefix(Animator animator) => !FloatingLadyEnemySyncHandler.IsFollower(animator);
}

[HarmonyPatch]
internal static class FloatingLadyAttackSyncPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MeltedLadyAnimatorInyector), "Attack");
        yield return AccessTools.Method(typeof(InkLadyAnimatorInjector), "Attack");
    }

    [HarmonyPostfix]
    private static void Postfix(Component __instance) => EnemyAttackRelay.NotifyIfAuthority(__instance);
}

[HarmonyPatch]
internal static class FloatingLadyTeleportOutPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MeltedLadyAnimatorInyector), "TeleportOut");
        yield return AccessTools.Method(typeof(InkLadyAnimatorInjector), "TeleportOut");
    }

    [HarmonyPostfix]
    private static void Postfix(Component __instance)
    {
        FloatingLadyEnemySyncHandler handler = FloatingLadyEnemySyncHandler.Of(__instance);
        if (handler != null && handler.IsAuthority) handler.IsAway = true;
    }
}

[HarmonyPatch]
internal static class FloatingLadyTeleportInPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MeltedLadyAnimatorInyector), "TeleportIn");
        yield return AccessTools.Method(typeof(InkLadyAnimatorInjector), "TeleportIn");
    }

    [HarmonyPostfix]
    private static void Postfix(Component __instance)
    {
        FloatingLadyEnemySyncHandler handler = FloatingLadyEnemySyncHandler.Of(__instance);
        if (handler != null && handler.IsAuthority) handler.IsAway = false;
    }
}

[HarmonyPatch]
internal static class FloatingLadyNativeDeathPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(MeltedLadyEnemy), "Damage", new[] { typeof(Hit) });
        yield return AccessTools.Method(typeof(InkLady), "Damage", new[] { typeof(Hit) });
    }

    [HarmonyPostfix]
    private static void Postfix(FloatingLady __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<FloatingLadyEnemySyncHandler>()?.NoteNativeDeath();
    }
}
