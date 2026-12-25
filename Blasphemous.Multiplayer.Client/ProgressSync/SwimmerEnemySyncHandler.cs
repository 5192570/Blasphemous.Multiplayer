using Framework.FrameworkCore;
using Gameplay.GameControllers.Enemies.Swimmer.AI;
using Gameplay.GameControllers.Enemies.Swimmer.Animator;
using Gameplay.GameControllers.Enemies.Swimmer.Attack;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using SwimmerEnemy = Gameplay.GameControllers.Enemies.Swimmer.Swimmer;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the burrowing swimmers (<see cref="SwimmerEnemy"/>, EN28).
///
/// The authority runs vanilla: it surfaces and swims toward its target, then leaps out. A follower's
/// behaviour update is skipped and its controller and platform collision are off, so snapshots move it. SpecialState carries
/// what drives its clips: bit 0 surfaced, bit 1 on the ground, bit 2 falling, bit 3 attacking. The
/// leap's clip events then fire the follower's own projectiles, which hurt only its own Penitent.
/// </summary>
public sealed class SwimmerEnemySyncHandler : EnemySyncHandler
{
    private const byte Surfaced = 1;
    private const byte Grounded = 2;
    private const byte Falling = 4;
    private const byte Leaping = 8;
    private static readonly int DeathTrigger = Animator.StringToHash("DEATH");
    private static readonly int GroundedBool = Animator.StringToHash("GROUNDED");

    private static readonly System.Reflection.MethodInfo VisibleSetter =
        AccessTools.PropertySetter(typeof(SwimmerBehaviour), "IsVisible");

    private SwimmerEnemy _swimmer;
    private bool _isAuthority = true;
    private byte _mirrored = Grounded;
    private bool _deathPlayed;

    protected override void OnAttach() => _swimmer = Enemy as SwimmerEnemy;

    internal override bool IsWalking => _swimmer != null && _swimmer.Behaviour != null && _swimmer.Behaviour.IsSwimming;
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;
    internal bool MirroredGrounded => (_mirrored & Grounded) != 0;

    private bool IsDead => _swimmer == null || _swimmer.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            if (_swimmer == null || _swimmer.Behaviour == null || _swimmer.Controller == null) return Grounded;
            int state = 0;
            if (_swimmer.SpriteRenderer != null && _swimmer.SpriteRenderer.color.a > 0.5f) state |= Surfaced;
            if (_swimmer.Status.IsGrounded) state |= Grounded;
            if (_swimmer.Controller.PlatformCharacterPhysics.VSpeed < -0.1f) state |= Falling;
            if (_swimmer.Behaviour.IsTriggerAttack) state |= Leaping;
            return (byte)state;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_swimmer == null || _swimmer.Behaviour == null) return;
        bool wasFollower = !_isAuthority;
        _isAuthority = authority;
        if (!authority)
        {
            _mirrored = SpecialState;
            _swimmer.Behaviour.StopAllCoroutines();
            if (_swimmer.Controller != null) _swimmer.Behaviour.StopMovement();
        }
        if (_swimmer.Controller != null && !IsDead && (wasFollower || !authority)) _swimmer.Controller.enabled = authority;
        // Its platform collider solves collisions on its own, apart from the controller. Left on, it
        // stops the snapshot movement at platforms the authority leapt up through.
        if (_swimmer.Collider != null && !IsDead && (wasFollower || !authority)) _swimmer.Behaviour.EnableCollision = authority;
        if (authority && wasFollower && _swimmer.Input != null)
        {
            _swimmer.Input.Jump = false;
            _swimmer.Behaviour.IsTriggerAttack = false;
            // The behaviour only fades when this flag disagrees with what it wants.
            if (_swimmer.SpriteRenderer != null)
                VisibleSetter?.Invoke(_swimmer.Behaviour, new object[] { _swimmer.SpriteRenderer.color.a > 0.5f });
        }
    }

    internal override void SetTarget(GameObject target)
    {
        if (_swimmer != null && target != null) _swimmer.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead || _swimmer.Behaviour == null) return;
        _swimmer.entityCurrentState = (EntityStates)state;
        _swimmer.Behaviour.IsSwimming = walking;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_swimmer.Status.Orientation != facing) _swimmer.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || IsDead || _swimmer.Behaviour == null || _swimmer.AnimatorInjector == null) return;
        byte previous = _mirrored;
        _mirrored = state;
        Animator animator = _swimmer.Animator;

        bool surfaced = (state & Surfaced) != 0;
        if (surfaced != ((previous & Surfaced) != 0)) _swimmer.AnimatorInjector.SpriteVisible(surfaced, 0.5f);

        _swimmer.Status.IsGrounded = MirroredGrounded;
        if (animator != null) animator.SetBool(GroundedBool, MirroredGrounded);

        bool leaping = (state & Leaping) != 0;
        if (leaping && (previous & Leaping) == 0)
        {
            _swimmer.Behaviour.IsTriggerAttack = true;
            SwimmerAttack attack = _swimmer.GetComponentInChildren<SwimmerAttack>();
            if (attack != null) attack.JumpPosition = _swimmer.transform.position;
        }

        // Vanilla leaves the rising clip when its own speed turns downward, which a follower's never does.
        if ((state & Falling) != 0 && animator != null && animator.GetCurrentAnimatorStateInfo(0).IsName("Ascending"))
            animator.Play("MaxHeight");
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (!IsDead && _swimmer.ColorFlash != null) _swimmer.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_swimmer == null || _deathPlayed || _swimmer.AnimatorInjector == null) return;
        _deathPlayed = true;
        if (_swimmer.Controller != null) _swimmer.Controller.enabled = false;
        if (_swimmer.Animator != null) _swimmer.Animator.ResetTrigger(DeathTrigger);
        _swimmer.AnimatorInjector.Death();
    }

    internal void NoteNativeDeath() => _deathPlayed = true;

    internal static SwimmerEnemySyncHandler FollowerOf(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        SwimmerEnemySyncHandler handler = component.GetComponentInParent<SwimmerEnemySyncHandler>();
        return handler == null || handler.IsAuthority ? null : handler;
    }
}

[HarmonyPatch(typeof(SwimmerBehaviour), nameof(SwimmerBehaviour.OnUpdate))]
internal static class SwimmerFollowerUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(SwimmerBehaviour __instance) => SwimmerEnemySyncHandler.FollowerOf(__instance) == null;
}

/// <summary>A follower's controller is off; its grounded flag comes from the authority.</summary>
[HarmonyPatch(typeof(SwimmerAnimatorInyector), nameof(SwimmerAnimatorInyector.SetJumpParam))]
internal static class SwimmerFollowerGroundedPatch
{
    [HarmonyPrefix]
    private static bool Prefix(SwimmerAnimatorInyector __instance)
    {
        SwimmerEnemySyncHandler handler = SwimmerEnemySyncHandler.FollowerOf(__instance);
        if (handler == null) return true;
        handler.Enemy.Status.IsGrounded = handler.MirroredGrounded;
        return false;
    }
}

/// <summary>The enemy copies its stopped controller's grounded flag every frame; put the authority's back.</summary>
[HarmonyPatch(typeof(SwimmerEnemy), "OnUpdate")]
internal static class SwimmerFollowerFlagPatch
{
    [HarmonyPostfix]
    private static void Postfix(SwimmerEnemy __instance)
    {
        SwimmerEnemySyncHandler handler = SwimmerEnemySyncHandler.FollowerOf(__instance);
        if (handler != null) __instance.Status.IsGrounded = handler.MirroredGrounded;
    }
}

[HarmonyPatch(typeof(SwimmerEnemy), nameof(SwimmerEnemy.Damage), new[] { typeof(Hit) })]
internal static class SwimmerNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(SwimmerEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<SwimmerEnemySyncHandler>()?.NoteNativeDeath();
    }
}
