using System;
using System.Collections.Generic;
using System.Reflection;
using Blasphemous.Multiplayer.Client.Network;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Stunt;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using LegionaryEnemy = Gameplay.GameControllers.Enemies.Legionary.Legionary;
using ViciousDasherEnemy = Gameplay.GameControllers.Enemies.ViciousDasher.ViciousDasher;
using NewFlagellantEnemy = Gameplay.GameControllers.Enemies.NewFlagellant.NewFlagellant;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// What one enemy shows of a parry. Everything here is presentation: none of it may call the
/// enemy's native Parry, Execution or Alive (hard rules in docs/devdocs/RULES.md).
/// </summary>
internal interface IEnemyParryPresentation
{
    /// <summary>This copy's own stagger flag (vanilla GotParry or its equivalent).</summary>
    bool IsParried { get; }

    /// <summary>Host: show a guest's parry on the authority copy: freeze the AI, stagger, open to hits.</summary>
    void BeginParryMirror();

    /// <summary>
    /// Host: the mirror ended. <paramref name="restore"/>: every parrier recovered, so do what the
    /// enemy's recovery shows (without its side effects). False: a hit, death or a native parry
    /// already moved the copy on; only drop bookkeeping.
    /// </summary>
    void EndParryMirror(bool restore);

    /// <summary>
    /// A hit landed on the staggered copy (the riposte): what the enemy's own Damage does to a parried
    /// copy. Returns whether that ends the stagger (false for enemies whose stagger only a timer ends).
    /// </summary>
    bool ApplyParriedHit();

    /// <summary>Follower: this client's own parry on its copy ended (riposte or recovery).</summary>
    // byAuthority: the authority's hit ended it, so the copy takes the authority's latest state.
    void OnOwnedParryEnded(bool byAuthority);
}

/// <summary>
/// The shared two-way parry episode (docs/devdocs/architecture/PARRY_AND_EXECUTION.md), one per enemy handler.
///
/// The player who parries owns the episode: their copy runs the vanilla stagger, recovery and
/// riposte. A follower owner reports parried (1), then normal (0) when its copy is no longer
/// parried, whatever ended it (polled, so the riposte, the recovery and any other vanilla exit take
/// one path). The scene host mirrors it on the authority copy through the enemy's presentation,
/// for a set of owners: a second guest parrying the same stagger joins it, and the mirror ends
/// only when the last owner recovers or leaves, so the host never resumes attacking while any
/// player still sees it staggered. A hit on the staggered copy ends it the vanilla way (the
/// riposte), as do death, authority loss and a native parry by the host's player. Never on a timer
/// (hard rule); the enemy's own recovery is suppressed while mirroring
/// (<see cref="EnemyParryRecoveryPatch"/>). The host's own native parry stays native: a guest's
/// report during it is not mirrored (the guest's copy plays its stagger out locally).
/// </summary>
internal sealed class EnemyParrySync
{
    private const float OwnerCheckInterval = 0.5f;

    private readonly Enemy _enemy;
    private readonly IEnemyParryPresentation _presentation;
    private readonly HashSet<string> _mirrorOwners = new HashSet<string>(StringComparer.Ordinal);
    private bool _isAuthority = true;
    private bool _mirroring;
    private bool _ownsLocalParry;
    private float _nextOwnerCheck;

    internal EnemyParrySync(Enemy enemy, IEnemyParryPresentation presentation)
    {
        _enemy = enemy;
        _presentation = presentation;
    }

    private bool IsDead => _enemy == null || _enemy.Status.Dead;
    private string Label => _enemy == null ? "Enemy" : _enemy.GetType().Name;

    internal bool IsMirroring => _mirroring;
    // Native recovery runs only on the copy whose player owns the stagger: the host's own parry
    // or a guest's own parry. A host mirror and a guest replaying someone else's parry skip it.
    internal bool SuppressNativeRecovery => _isAuthority ? _mirroring : !_ownsLocalParry;
    internal bool OwnsLocalParry => _ownsLocalParry;
    internal byte CombatState =>
        !IsDead && (_mirroring || _presentation.IsParried) ? EnemySyncHandler.CombatStateParried : EnemySyncHandler.CombatStateNormal;

    internal void SetAuthority(bool authority)
    {
        // A mirror belongs to the authority copy. A parry this copy owned as a follower is the
        // authority's own native episode from now on: nothing left to report.
        if (!authority) EndMirror("this copy is no longer the authority", restore: true);
        else _ownsLocalParry = false;
        _isAuthority = authority;
    }

    /// <summary>Every frame, from the handler's OnSyncUpdate.</summary>
    internal void Tick()
    {
        if (IsDead)
        {
            // Covers deaths that skip ApplyDeath, such as this client's own killing blow.
            if (_mirroring || _ownsLocalParry) OnDeath();
            return;
        }
        if (!_isAuthority)
        {
            if (_ownsLocalParry && !_presentation.IsParried) EndOwnedParry(byAuthority: false);
            return;
        }
        if (!_mirroring) return;
        if (!_presentation.IsParried)
        {
            // A hit ended the stagger on this copy the vanilla way (the host's own hit).
            EndMirror("stagger ended by a hit", restore: false);
            return;
        }
        if (Time.unscaledTime < _nextOwnerCheck) return;
        _nextOwnerCheck = Time.unscaledTime + OwnerCheckInterval;
        // A parrier who leaves the room never reports the end: their copy is unloaded with the scene.
        if (_mirrorOwners.RemoveWhere(owner => !EnemySyncHandler.IsPlayerInCurrentScene(owner)) > 0 && _mirrorOwners.Count == 0)
            EndMirror("the parriers left the room", restore: true);
    }

    /// <summary>The enemy's native Parry ran on this copy: this client's player parried it.</summary>
    internal void OnNativeParry()
    {
        if (IsDead) return;
        if (_isAuthority)
        {
            if (_mirroring) EndMirror("host parried natively", restore: false);
            return;
        }
        _ownsLocalParry = true;
        EnemyDeathSyncManager.ReportCombatStateChange(_enemy, EnemySyncHandler.CombatStateParried, "parry");
    }

    /// <summary>Host: a guest reported its parry (1) or its recovery (0).</summary>
    internal void ApplyRemote(byte state, string owner)
    {
        if (!_isAuthority || IsDead || string.IsNullOrEmpty(owner)) return;
        if (state == EnemySyncHandler.CombatStateNormal)
        {
            if (!_mirroring || !_mirrorOwners.Remove(owner)) return;
            if (_mirrorOwners.Count > 0)
            {
                Log($"parry mirror: {owner} recovered, still held for {_mirrorOwners.Count} other(s)");
                return;
            }
            EndMirror($"{owner} recovered", restore: true);
            return;
        }
        // State 2 (executable) never gets here: EnemyExecutionSync takes it.
        if (state != EnemySyncHandler.CombatStateParried) return;
        if (_mirroring)
        {
            if (_mirrorOwners.Add(owner)) Log($"parry mirror: {owner} joined ({_mirrorOwners.Count} owners)");
            return;
        }
        // The host's own player parried it natively: that episode stays native.
        if (_presentation.IsParried) return;

        _mirroring = true;
        _mirrorOwners.Clear();
        _mirrorOwners.Add(owner);
        _nextOwnerCheck = Time.unscaledTime + OwnerCheckInterval;
        _presentation.BeginParryMirror();
        Log($"mirrors parry (presentation only), owner={owner}, life={_enemy.CurrentLife:0.###}");
    }

    /// <summary>
    /// Authority, before the handler's hurt reaction to a reported hit: a hit on a staggered copy
    /// ends the stagger, mirrored or native, as the enemy's own Damage would (the riposte).
    /// </summary>
    internal void OnAuthoritativeHit()
    {
        if (!_isAuthority || IsDead || !_presentation.IsParried) return;
        if (_presentation.ApplyParriedHit() && _mirroring) EndMirror("riposte", restore: false);
    }

    // Follower: the authority's hit cue arrived while this client's player owns the stagger.
    // The authority hit the enemy, so the stagger is over there; follow it instead of waiting
    // for the local recovery. Presentation only: native Alive is never called.
    internal void OnRemoteHit()
    {
        if (_isAuthority || IsDead || !_ownsLocalParry || !_presentation.IsParried) return;
        if (!_presentation.ApplyParriedHit()) return;
        EndOwnedParry(byAuthority: true);
        SharedDiagnosticLogger.Info($"[CombatStateSync] {Label} own parry ended by the authority's hit");
    }

    /// <summary>
    /// An execution opened on this enemy (<see cref="EnemyExecutionSync"/>) and replaces the stagger. The owner's
    /// report of the window stands for the parry's end, so nothing is reported here.
    /// </summary>
    internal void OnExecutionWindow(bool nativeWindow)
    {
        EndMirror("execution opened", restore: !nativeWindow);
        _ownsLocalParry = false;
    }

    internal void OnDeath()
    {
        EndMirror("enemy died", restore: false);
        _ownsLocalParry = false;
    }

    private void EndOwnedParry(bool byAuthority)
    {
        _ownsLocalParry = false;
        _presentation.OnOwnedParryEnded(byAuthority);
        if (!IsDead) EnemyDeathSyncManager.ReportCombatStateChange(_enemy, EnemySyncHandler.CombatStateNormal, "parry ended");
    }

    private void EndMirror(string reason, bool restore)
    {
        if (!_mirroring) return;
        _mirroring = false;
        string owners = string.Join(", ", new List<string>(_mirrorOwners).ToArray());
        _mirrorOwners.Clear();
        _presentation.EndParryMirror(restore && !IsDead);
        Log($"parry mirror ended: {reason}, owners={owners}");
    }

    private void Log(string what) =>
        SharedDiagnosticLogger.Info($"[CombatStateSync] {Label} host {what}");
}

/// <summary>
/// Owner side of the core: the concrete Parry() overrides of the enemies on it (overrides, not
/// Enemy.Parry, whose body runs before the override has set its state). Add each enemy as it moves
/// onto the core.
/// </summary>
[HarmonyPatch]
internal static class EnemyParryReportPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(LegionaryEnemy), nameof(LegionaryEnemy.Parry));
        yield return AccessTools.Method(typeof(ViciousDasherEnemy), nameof(ViciousDasherEnemy.Parry));
        yield return AccessTools.Method(typeof(NewFlagellantEnemy), nameof(NewFlagellantEnemy.Parry));
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Enemies.Flagellant.Flagellant), nameof(Gameplay.GameControllers.Enemies.Flagellant.Flagellant.Parry));
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Enemies.ShieldMaiden.ShieldMaiden), nameof(Gameplay.GameControllers.Enemies.ShieldMaiden.ShieldMaiden.Parry));
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Enemies.Acolyte.Acolyte), nameof(Gameplay.GameControllers.Enemies.Acolyte.Acolyte.Parry));
    }

    [HarmonyPostfix]
    private static void Postfix(Enemy __instance)
    {
        if (!EnemySyncManager.IsConnected || !EnemySyncManager.TryGetHandler(__instance, out EnemySyncHandler handler)) return;
        handler.ParrySync?.OnNativeParry();
    }
}

/// <summary>
/// The parry stagger's own recovery (ParryBehaviour → Behaviour.Alive) for enemies on the core:
/// skipped on a corpse (Alive would revive it, as the WheelCarrier showed) and while the host
/// mirrors a guest's parry (only the parriers end it). Runs only while an enemy is in a Parry state.
/// Enemies whose recovery is a behaviour timer instead patch that timer themselves.
/// </summary>
[HarmonyPatch(typeof(ParryBehaviour), nameof(ParryBehaviour.OnStateUpdate))]
internal static class EnemyParryRecoveryPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator)
    {
        if (animator == null || !EnemySyncManager.IsConnected) return true;
        Enemy enemy = animator.GetComponentInParent<Enemy>();
        if (enemy == null || !EnemySyncManager.TryGetHandler(enemy, out EnemySyncHandler handler)) return true;
        EnemyParrySync parry = handler.ParrySync;
        if (parry == null) return true;
        return !enemy.Status.Dead && !parry.SuppressNativeRecovery;
    }
}
