using System.Collections.Generic;
using System.Reflection;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.CowardTrapper.AI;
using Gameplay.GameControllers.Enemies.CowardTrapper.Attack;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using CowardTrapperEnemy = Gameplay.GameControllers.Enemies.CowardTrapper.CowardTrapper;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the coward trapper (<see cref="CowardTrapperEnemy"/>, EN29).
///
/// Vanilla: CowardTrapperBehaviour.OnUpdate (re-enabled every frame by CowardTrapper.OnUpdate once
/// it has a target) raises RUN (Scared clip) when a seen target comes within ActivationDistance; the
/// clip's event calls AnimatorInjector.Run, which starts a run-away coroutine away from the target
/// and sets RUNNING. While running it drops a trap every SpawningTrapInterval (at most 3 alive, not
/// on one-way platforms). A trap (CowardTrap) hurts a collider tagged Penitent once and breaks;
/// any hit breaks it too; it breaks itself after 4 s.
///
/// Online, the authority runs that against EnemySync's committed target (vision sees puppets,
/// VisionConeRemotePlayerPatch). Followers skip the behaviour update and the run coroutine, turn the
/// controller off, take position and facing from snapshots and play the authority's animator state
/// (Idle, Scared, Run) from SpecialState. Traps are shared props (EnemyPropSync): the authority numbers
/// each trap in drop order and announces it with its position, followers drop the same trap there.
/// A trap still only hurts the local Penitent (a puppet walks through it), but when it breaks on any
/// screen, by a hit or by hurting that screen's player, it breaks on every screen. Breaking itself
/// after 4 s happens on each copy on its own. Hits play HURT and flash; death plays DEATH, whose clip event
/// deactivates the object.
/// </summary>
public sealed class CowardTrapperEnemySyncHandler : EnemySyncHandler
{
    private static readonly string[] PhaseStates = { "Idle", "Scared", "Run" };
    private const byte PhaseIdle = 0;
    private const byte PhaseRun = 2;
    private static readonly int[] PhaseHashes =
    {
        Animator.StringToHash("Idle"), Animator.StringToHash("Scared"), Animator.StringToHash("Run"),
    };
    private static readonly int HurtStateHash = Animator.StringToHash("Hurt");
    private static readonly int DeathStateHash = Animator.StringToHash("Death");

    private CowardTrapperEnemy _trapper;
    private bool _isAuthority = true;
    private readonly Dictionary<int, CowardTrap> _trapsByIndex = new Dictionary<int, CowardTrap>();
    private readonly Dictionary<CowardTrap, int> _indexByTrap = new Dictionary<CowardTrap, int>();
    private int _lastTrapIndex;
    private bool _applyingRemoteProp;
    private bool _deathPlayed;
    private byte _appliedPhase = byte.MaxValue;
    // The prefab's StateMachine setting, restored if a follower copy becomes the authority.
    private bool _stateMachineEnabled;

    protected override void OnAttach()
    {
        _trapper = Enemy as CowardTrapperEnemy;
        if (_trapper != null && _trapper.StateMachine != null) _stateMachineEnabled = _trapper.StateMachine.enabled;
    }

    internal override bool IsWalking => false;
    // HURT is a trigger, not EntityStates.Hurt, so hits are broadcast from the damage itself.
    internal override bool SyncHitOnDamage => true;
    internal bool IsFollowerCopy => !_isAuthority;

    private bool IsDead => _trapper == null || _trapper.Status.Dead;

    internal override byte SpecialState
    {
        get
        {
            Animator animator = _trapper == null ? null : _trapper.Animator;
            if (animator == null) return PhaseIdle;
            int hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            for (byte phase = 0; phase < PhaseHashes.Length; phase++)
                if (PhaseHashes[phase] == hash) return phase;
            // Hurt keeps the phase it interrupted: RUNNING tells which one it returns to.
            return animator.GetBool("RUNNING") ? PhaseRun : PhaseIdle;
        }
    }

    internal override void SetAuthority(bool authority)
    {
        if (_trapper == null) return;
        _isAuthority = authority;
        if (_trapper.Controller != null) _trapper.Controller.enabled = authority && !IsDead;
        if (_trapper.StateMachine != null) _trapper.StateMachine.enabled = authority && _stateMachineEnabled && !IsDead;
        if (authority) return;

        _appliedPhase = byte.MaxValue;
        if (_trapper.Behaviour != null) _trapper.Behaviour.StopAllCoroutines();
        if (_trapper.Input != null) _trapper.Input.HorizontalInput = 0f;
        if (Core.Logic.Penitent != null) _trapper.Target = Core.Logic.Penitent.gameObject;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_trapper != null && target != null) _trapper.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_trapper == null || IsDead) return;
        _trapper.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        // Vanilla RunAway sets the facing and flipX by hand; SetOrientation does both.
        if (_trapper.Status.Orientation != facing || _trapper.SpriteRenderer.flipX != (facing == EntityOrientation.Left))
            _trapper.SetOrientation(facing);
    }

    internal override void ApplySpecialState(byte state, string authorityName)
    {
        if (_isAuthority || _trapper == null || IsDead || state >= PhaseStates.Length || state == _appliedPhase) return;
        _appliedPhase = state;
        Animator animator = _trapper.Animator;
        if (animator == null) return;
        animator.SetBool("RUNNING", state == PhaseRun);
        animator.ResetTrigger("RUN");
        int current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        // A hurt clip plays out (it leaves by RUNNING), and death is final.
        if (current == PhaseHashes[state] || current == HurtStateHash || current == DeathStateHash) return;
        animator.Play(PhaseStates[state]);
    }

    // Authority, from AddTrap: number the trap and announce it.
    internal void OnTrapAdded(CowardTrap trap)
    {
        if (trap == null || _applyingRemoteProp || !_isAuthority || !EnemySyncManager.IsConnected) return;
        int index = ++_lastTrapIndex;
        RegisterTrap(index, trap);
        EnemyPropSync.Send(_trapper, PropSpawned, index, trap.transform.position);
    }

    // Any copy: a hit or the local Penitent broke one of this trapper's traps.
    internal void OnTrapBrokenLocally(CowardTrap trap)
    {
        if (trap == null || _applyingRemoteProp || !IsOwnTrap(trap, out int index)) return;
        EnemyPropSync.Send(_trapper, PropBroken, index, trap.transform.position);
    }

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName)
    {
        if (_trapper == null || _trapper.Attack == null || _trapper.Behaviour == null) return;
        _applyingRemoteProp = true;
        try
        {
            if (op == PropSpawned)
            {
                if (_isAuthority || IsDead) return;
                // Vanilla SpawnTraps at the authority's drop point.
                GameObject trapObject = _trapper.Attack.SummonAreaOnPoint(position);
                CowardTrap trap = trapObject == null ? null : trapObject.GetComponent<CowardTrap>();
                if (trap == null) return;
                trap.SetOwner(_trapper);
                _trapper.Behaviour.AddTrap(trap);
                RegisterTrap(index, trap);
            }
            else if (op == PropBroken && _trapsByIndex.TryGetValue(index, out CowardTrap trap) && IsOwnTrap(trap, out int current) && current == index)
            {
                CowardTrapBreak.Break(trap);
            }
        }
        finally
        {
            _applyingRemoteProp = false;
        }
    }

    private void RegisterTrap(int index, CowardTrap trap)
    {
        // Traps are pooled: a reused one drops the number it had before.
        if (_indexByTrap.TryGetValue(trap, out int previous)) _trapsByIndex.Remove(previous);
        _trapsByIndex[index] = trap;
        _indexByTrap[trap] = index;
        // A follower that becomes the authority carries on the numbering.
        if (index > _lastTrapIndex) _lastTrapIndex = index;
    }

    // The pool is shared between trappers, so a number only counts while this trapper still owns it.
    private bool IsOwnTrap(CowardTrap trap, out int index)
    {
        index = 0;
        return trap != null && trap.WeaponOwner == _trapper && trap.gameObject.activeInHierarchy &&
            _indexByTrap.TryGetValue(trap, out index);
    }

    internal override void ApplyRemoteHit(byte orientation) => PlayHit();

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_trapper == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        PlayHit();
    }

    // Vanilla CowardTrapper.Damage without the life change.
    private void PlayHit()
    {
        if (_trapper == null || IsDead || _trapper.AnimatorInjector == null) return;
        _trapper.AnimatorInjector.Hurt();
        if (_trapper.ColorFlash != null) _trapper.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla CowardTrapper.Damage on death: DEATH and the damage area off. The clip's event
        // deactivates the object.
        if (_trapper == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_trapper.Behaviour != null) _trapper.Behaviour.StopAllCoroutines();
        if (_trapper.Input != null) _trapper.Input.HorizontalInput = 0f;
        if (_trapper.DamageArea != null && _trapper.DamageArea.DamageAreaCollider != null)
            _trapper.DamageArea.DamageAreaCollider.enabled = false;
        if (_trapper.AnimatorInjector != null) _trapper.AnimatorInjector.Death();
    }

    internal static CowardTrapperEnemySyncHandler Find(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        CowardTrapperEnemy trapper = component.GetComponentInParent<CowardTrapperEnemy>();
        return trapper == null ? null : trapper.GetComponent<CowardTrapperEnemySyncHandler>();
    }
}

/// <summary>Followers: no scare check and no trap drops of their own (CowardTrapper.OnUpdate re-enables the behaviour every frame).</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrapperBehaviour), nameof(CowardTrapperBehaviour.OnUpdate))]
internal static class CowardTrapperFollowerUpdatePatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(CowardTrapperBehaviour __instance)
    {
        CowardTrapperEnemySyncHandler handler = CowardTrapperEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>Followers: the Scared clip's event must not start a run of their own (position comes from snapshots).</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrapperBehaviour), nameof(CowardTrapperBehaviour.StartRun))]
internal static class CowardTrapperFollowerRunPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(CowardTrapperBehaviour __instance)
    {
        CowardTrapperEnemySyncHandler handler = CowardTrapperEnemySyncHandler.Find(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

/// <summary>Authority: numbers and announces each dropped trap.</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrapperBehaviour), nameof(CowardTrapperBehaviour.AddTrap))]
internal static class CowardTrapperTrapSyncPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(CowardTrapperBehaviour __instance, CowardTrap trap)
    {
        CowardTrapperEnemySyncHandler handler = CowardTrapperEnemySyncHandler.Find(__instance);
        if (handler != null) handler.OnTrapAdded(trap);
    }
}

/// <summary>Breaking a trap: by reflection on the vanilla members, and the report of a local break.</summary>
internal static class CowardTrapBreak
{
    private static readonly FieldInfo Destroyed = HarmonyLib.AccessTools.Field(typeof(CowardTrap), "_destroyed");
    private static readonly MethodInfo Dispose = HarmonyLib.AccessTools.Method(typeof(CowardTrap), "Dispose");

    internal static bool IsBroken(CowardTrap trap) => Destroyed != null && trap != null && (bool)Destroyed.GetValue(trap);

    // Vanilla Dispose: sound, DESTROY, out of the owner's list, collider off.
    internal static void Break(CowardTrap trap)
    {
        if (Dispose != null && trap != null && !IsBroken(trap)) Dispose.Invoke(trap, null);
    }

    internal static void ReportIfBroken(CowardTrap trap, bool wasBroken)
    {
        if (wasBroken || !EnemySyncManager.IsConnected || !IsBroken(trap) || trap.WeaponOwner == null) return;
        CowardTrapperEnemySyncHandler handler = trap.WeaponOwner.GetComponent<CowardTrapperEnemySyncHandler>();
        if (handler != null) handler.OnTrapBrokenLocally(trap);
    }
}

/// <summary>A hit breaks the trap: every screen breaks it.</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrap), nameof(CowardTrap.Damage))]
internal static class CowardTrapHitSyncPatch
{
    private static void Prefix(CowardTrap __instance, out bool __state) => __state = CowardTrapBreak.IsBroken(__instance);
    private static void Postfix(CowardTrap __instance, bool __state) => CowardTrapBreak.ReportIfBroken(__instance, __state);
}

/// <summary>The trap hurt the local Penitent and broke: every screen breaks it.</summary>
[HarmonyLib.HarmonyPatch(typeof(CowardTrap), "OnEnter")]
internal static class CowardTrapContactSyncPatch
{
    private static void Prefix(CowardTrap __instance, out bool __state) => __state = CowardTrapBreak.IsBroken(__instance);
    private static void Postfix(CowardTrap __instance, bool __state) => CowardTrapBreak.ReportIfBroken(__instance, __state);
}
