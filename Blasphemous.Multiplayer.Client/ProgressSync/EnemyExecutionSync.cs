using System;
using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Combat;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using Tools.Level;
using Tools.Level.Interactables;
using UnityEngine;
using AcolyteEnemy = Gameplay.GameControllers.Enemies.Acolyte.Acolyte;
using AxeRollerEnemy = Gameplay.GameControllers.Enemies.Roller.AxeRoller;
using BishopEnemy = Gameplay.GameControllers.Enemies.Bishop.Bishop;
using CrossCrawlerEnemy = Gameplay.GameControllers.Enemies.CrossCrawler.CrossCrawler;
using FlagellantEnemy = Gameplay.GameControllers.Enemies.Flagellant.Flagellant;
using MeninaEnemy = Gameplay.GameControllers.Enemies.Menina.Menina;
using NewFlagellantEnemy = Gameplay.GameControllers.Enemies.NewFlagellant.NewFlagellant;
using NunEnemy = Gameplay.GameControllers.Enemies.Nun.Nun;
using RangedBoomerangEnemy = Gameplay.GameControllers.Enemies.RangedBoomerang.RangedBoomerang;
using RollerEnemy = Gameplay.GameControllers.Enemies.Roller.Roller;
using RunnerEnemy = Gameplay.GameControllers.Enemies.Runner.Runner;
using ShieldMaidenEnemy = Gameplay.GameControllers.Enemies.ShieldMaiden.ShieldMaiden;
using ViciousDasherEnemy = Gameplay.GameControllers.Enemies.ViciousDasher.ViciousDasher;
using WalkingTombEnemy = Gameplay.GameControllers.Enemies.WalkingTomb.WalkingTomb;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// The shared execution window (docs/devdocs/architecture/PARRY_AND_EXECUTION.md), one per executable enemy,
/// owned by its <see cref="EnemySync"/>.
///
/// The player whose hit opens an execution owns the window. Their copy runs it natively: prompt, finisher, the
/// quick kill, the stun running out. Every other copy is a mirror: AI off, enemy hidden and out of reach of
/// hits, the execution prefab shown as a picture. The window ends when the enemy dies, when every owner
/// recovered or left the room, or with the authority. Never on a timer, and a mirror never calls the enemy's
/// native Execution or Alive (hard rules in docs/devdocs/RULES.md).
///
/// Transport: a guest reports state 2, then 0 (EnemyStateReport); the scene host shows the window to followers
/// as <see cref="WindowSpecialState"/> in its snapshots; the finisher is EnemyExecutionStarted; the death is
/// the normal one. Two players who open it at the same moment both own it, and the first kill wins.
///
/// Whether this player's hits open executions is their own setting (<see cref="Config.coopExecutions"/>, off by
/// default). Mirroring a teammate's window needs no setting.
/// </summary>
internal sealed class EnemyExecutionSync
{
    /// <summary>Reserved SpecialState value, for every handler: an execution window is open.</summary>
    internal const byte WindowSpecialState = 254;
    /// <summary>Marks the damage report of the hit that opened a window: the host never lets it kill.</summary>
    internal const string OpeningHitPrefix = "execution-opening:";

    private const float OwnerCheckInterval = 0.5f;
    // After the own window ends, the host's snapshots still show it until the report lands.
    private const float OwnWindowEchoHold = 1f;

    /// <summary>
    /// Enemies on this core, with the looping sounds their native Execution stops. A new enemy needs a row here,
    /// DisableExecutionOnline in its handler, and a handler whose SetAuthority(false) makes the copy inert.
    /// </summary>
    private static readonly Dictionary<Type, Action<Enemy>> SupportedEnemies = new Dictionary<Type, Action<Enemy>>
    {
        { typeof(AcolyteEnemy), null },
        { typeof(AxeRollerEnemy), enemy => ((AxeRollerEnemy)enemy).Audio.StopRolling() },
        { typeof(BishopEnemy), enemy => ((BishopEnemy)enemy).Audio.StopAll() },
        { typeof(CrossCrawlerEnemy), enemy => ((CrossCrawlerEnemy)enemy).Audio.StopAll() },
        { typeof(FlagellantEnemy), null },
        { typeof(MeninaEnemy), enemy => ((MeninaEnemy)enemy).Audio.StopAttack() },
        { typeof(NewFlagellantEnemy), null },
        { typeof(NunEnemy), null },
        { typeof(RangedBoomerangEnemy), enemy => ((RangedBoomerangEnemy)enemy).Audio.StopAll() },
        { typeof(RollerEnemy), enemy => ((RollerEnemy)enemy).Audio.StopRolling() },
        { typeof(RunnerEnemy), enemy => ((RunnerEnemy)enemy).Audio.StopScream() },
        { typeof(ShieldMaidenEnemy), null },
        { typeof(ViciousDasherEnemy), null },
        { typeof(WalkingTombEnemy), enemy => ((WalkingTombEnemy)enemy).Audio.StopAttack() },
    };

    private static readonly int IdleStateHash = Animator.StringToHash("Idle");
    private static Enemy _predictedDeathEnemy;
    private static int _predictedDeathFrame = -1;

    private enum Window
    {
        Closed,
        /// <summary>This client's player opened it: the game runs it.</summary>
        Native,
        /// <summary>Another player opened it: presentation only.</summary>
        Mirror,
    }

    private readonly EnemySync _sync;
    private readonly EnemySyncHandler _handler;
    private readonly Enemy _enemy;
    // Scene host only: the guests who hold the window open (also next to the host's own native one).
    private readonly HashSet<string> _owners = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<Collider2D> _disabledColliders = new List<Collider2D>();
    private Window _window;
    private bool _localFinisher;
    private bool _handlerFrozen;
    private bool _remoteFinisher;
    private bool _remoteFinisherEnded;
    private ExecutionPresentation _presentation;
    private float _ignoreEchoUntil;
    private float _nextOwnerCheck;

    private EnemyExecutionSync(EnemySync sync, EnemySyncHandler handler)
    {
        _sync = sync;
        _handler = handler;
        _enemy = handler.Enemy;
    }

    internal static EnemyExecutionSync Create(EnemySync sync, EnemySyncHandler handler) =>
        SupportedEnemies.ContainsKey(handler.Enemy.GetType()) ? new EnemyExecutionSync(sync, handler) : null;

    internal static EnemyExecutionSync Find(Enemy enemy)
    {
        EnemySync sync = enemy == null ? null : enemy.GetComponent<EnemySync>();
        return sync == null ? null : sync.Execution;
    }

    private static bool EnabledForLocalPlayer =>
        Main.Multiplayer != null && Main.Multiplayer.config != null && Main.Multiplayer.config.coopExecutions;

    private bool IsDead => _enemy == null || _enemy.Status.Dead;

    internal bool IsWindowOpen => _window != Window.Closed;

    /// <summary>
    /// The finisher and the quick kill use KillEntity, outside any captured hit: this client reports that death.
    /// So does a host whose copy finished showing a guest's finisher without the kill having arrived.
    /// </summary>
    internal bool OwnsUnattributedDeath => _window == Window.Native || (_window == Window.Mirror && _remoteFinisherEnded && _sync.IsAuthority);

    // ---- Opening -------------------------------------------------------------------------------

    /// <summary>Whether a hit by this client's player may open an execution on this copy right now.</summary>
    internal bool AllowsOpening =>
        EnabledForLocalPlayer && _window == Window.Closed && !IsDead &&
        // The new flagellant takes the hit's damage before it asks: a hit that already killed it opens nothing.
        !(ReferenceEquals(_predictedDeathEnemy, _enemy) && _predictedDeathFrame == Time.frameCount);

    /// <summary>Follower: a local hit would have killed this enemy; the authority decides.</summary>
    internal static void NotePredictedDeath(Enemy enemy)
    {
        _predictedDeathEnemy = enemy;
        _predictedDeathFrame = Time.frameCount;
    }

    private void OpenNative()
    {
        _window = Window.Native;
        _localFinisher = false;
        _handler.ParrySync?.OnExecutionWindow(nativeWindow: true);
        // Ending a parry mirror may have restarted the tree that the native Execution stopped.
        if (_enemy.EnemyBehaviour != null) _enemy.EnemyBehaviour.StopBehaviour();
        // Vanilla culls the hidden enemy's animator. EnemySync keeps it animated off screen, so its parry timer
        // (Alive) or an attack clip's events would run on under the prompt.
        if (_enemy.Animator != null) _enemy.Animator.enabled = false;
        Log("opened by the local player");
        EnemyDeathSyncManager.ReportCombatStateChange(_enemy, EnemySyncHandler.CombatStateExecutable, "execution");
    }

    /// <summary>The local player pressed the prompt.</summary>
    internal void OnLocalFinisher(Execution execution)
    {
        if (_window != Window.Native || _localFinisher) return;
        _localFinisher = true;
        EnemyDeathSyncManager.ReportExecutionStarted(_enemy, execution);
    }

    // ---- Every frame ---------------------------------------------------------------------------

    /// <summary>From EnemySync.Update, after the handler's own update.</summary>
    internal void Tick()
    {
        if (_enemy == null) return;
        switch (_window)
        {
            case Window.Closed:
                // Set by the native Execution (EnemyBehaviour.Execution), cleared by Alive.
                if (_enemy.IsStunt && !IsDead && EnabledForLocalPlayer && EnemySyncManager.IsConnected) OpenNative();
                break;
            case Window.Native:
                // Killed by this player: the game plays it out and removes the enemy.
                if (IsDead) break;
                RemoveAbsentOwners();
                if (!_enemy.IsStunt) CloseRecoveredNative();
                break;
            case Window.Mirror:
                if (_remoteFinisher) TickRemoteFinisher();
                else if (!IsDead && _sync.IsAuthority && RemoveAbsentOwners() && _owners.Count == 0)
                    EndMirror("the owners left the room", recovered: true);
                break;
        }
    }

    // True when a check ran. An owner who leaves the room never reports the end.
    private bool RemoveAbsentOwners()
    {
        if (!_sync.IsAuthority || Time.unscaledTime < _nextOwnerCheck) return false;
        _nextOwnerCheck = Time.unscaledTime + OwnerCheckInterval;
        _owners.RemoveWhere(owner => !EnemySyncHandler.IsPlayerInCurrentScene(owner));
        return true;
    }

    // The stun ran out and the game's own Alive brought the enemy back on this copy.
    private void CloseRecoveredNative()
    {
        _window = Window.Closed;
        RestoreAnimator();
        Log("ran out for the local player");
        EnemyDeathSyncManager.ReportCombatStateChange(_enemy, EnemySyncHandler.CombatStateNormal, "execution ended");
        if (!_sync.IsAuthority)
        {
            _ignoreEchoUntil = Time.unscaledTime + OwnWindowEchoHold;
            // Alive restarts the AI; a follower's stays off.
            _handler.SetAuthority(false);
            return;
        }
        if (_owners.Count > 0) BeginMirror(null);
        else if (_handlerFrozen) ResumeHandler();
    }

    // ---- Scene host: guests' reports -----------------------------------------------------------

    /// <summary>Scene host: a guest's combat state report. True when it was about the window.</summary>
    internal bool ApplyReport(byte state, string owner)
    {
        if (!_sync.IsAuthority || string.IsNullOrEmpty(owner)) return false;
        if (state == EnemySyncHandler.CombatStateExecutable)
        {
            if (IsDead) return true;
            _owners.Add(owner);
            if (_window == Window.Closed) BeginMirror(owner);
            else Log($"{owner} also holds it");
            return true;
        }
        if (_window == Window.Closed) return false;
        // A parry during the window: the enemy is already out of the fight for everyone.
        if (state != EnemySyncHandler.CombatStateNormal) return true;
        if (_owners.Remove(owner) && _owners.Count == 0 && _window == Window.Mirror && !_remoteFinisher && !IsDead)
            EndMirror($"ran out for {owner}", recovered: true);
        return true;
    }

    /// <summary>Scene host: while a window is open, only the players who hold it can hurt the enemy.</summary>
    internal bool RefusesHitFrom(string playerName) => IsWindowOpen && !_owners.Contains(playerName);

    // ---- Followers: the host's snapshots -------------------------------------------------------

    /// <summary>
    /// Follower: takes the window from a snapshot. True when the handler must not see that snapshot, because
    /// this copy is in a window or the value is only an echo of one that just ended here.
    /// </summary>
    internal bool FilterSnapshot(byte specialState)
    {
        if (_window == Window.Native || (_remoteFinisher && !_remoteFinisherEnded)) return true;
        if (specialState != WindowSpecialState)
        {
            _ignoreEchoUntil = 0f;
            if (_window == Window.Mirror) EndMirror("the scene host ended it", recovered: false);
            return false;
        }
        if (_window == Window.Closed && Time.unscaledTime >= _ignoreEchoUntil) BeginMirror(null);
        return true;
    }

    // ---- Authority changes ---------------------------------------------------------------------

    /// <summary>Before the handler takes its new role. A mirror belonged to the old one.</summary>
    internal void OnAuthorityChanging()
    {
        _owners.Clear();
        _handlerFrozen = false;
        if (_window == Window.Mirror && !_remoteFinisher) EndMirror("scene authority changed", recovered: false, resume: false);
    }

    /// <summary>After it: the handler may have started the AI under this player's own window.</summary>
    internal void OnAuthorityChanged()
    {
        if (IsWindowOpen && !IsDead) FreezeHandler();
    }

    /// <summary>The new scene host does not know about a window this player holds.</summary>
    internal void OnEpochChanged()
    {
        if (_window == Window.Native && !IsDead && !_sync.IsAuthority)
            EnemyDeathSyncManager.ReportCombatStateChange(_enemy, EnemySyncHandler.CombatStateExecutable, "scene authority changed");
    }

    // ---- Mirror --------------------------------------------------------------------------------

    private void BeginMirror(string owner)
    {
        _window = Window.Mirror;
        _remoteFinisher = false;
        _remoteFinisherEnded = false;
        _nextOwnerCheck = Time.unscaledTime + OwnerCheckInterval;
        _handler.ParrySync?.OnExecutionWindow(nativeWindow: false);
        FreezeHandler();
        StopLoopingAudio();

        _enemy.IsAttacking = false;
        // No contact damage and no push while stunned (ContactDamage, EntityDisplacement).
        _enemy.IsStunt = true;
        Animator animator = _enemy.Animator;
        if (animator != null)
        {
            // A pending HURT would otherwise fire when the enemy comes back.
            ResetTriggers(animator);
            animator.enabled = false;
        }
        // Out of reach of this client's player, and an attack caught mid-swing stops hurting.
        _disabledColliders.Clear();
        foreach (Collider2D collider in _enemy.GetComponentsInChildren<Collider2D>(true))
        {
            if (!collider.enabled) continue;
            collider.enabled = false;
            _disabledColliders.Add(collider);
        }

        _presentation = ExecutionPresentation.Create(_enemy, PlayerSide(owner));
        // Without a picture the enemy stays visible, standing still.
        if (_presentation != null && _enemy.SpriteRenderer != null) _enemy.SpriteRenderer.enabled = false;
        Log($"mirrored (presentation only), owner={owner ?? "unknown"}");
    }

    private EntityOrientation PlayerSide(string owner)
    {
        OtherPlayerScript avatar = ExecutionPresentation.FindAvatar(owner);
        if (avatar == null) return _enemy.Status.Orientation;
        return avatar.transform.position.x < _enemy.transform.position.x ? EntityOrientation.Left : EntityOrientation.Right;
    }

    // recovered: the stun ran out, so the host does what the native Alive does to its health.
    private void EndMirror(string reason, bool recovered, bool resume = true)
    {
        ShowEnemy();
        _window = Window.Closed;
        _owners.Clear();
        Log($"mirror ended: {reason}");
        if (IsDead) return;

        if (recovered && _sync.IsAuthority)
        {
            // Nun.Alive is the one that keeps the health.
            if (!(_enemy is NunEnemy)) _enemy.CurrentLife = _enemy.Stats.Life.Base / 2f;
            EnemyDeathSyncManager.ReportCombatStateChange(_enemy, EnemySyncHandler.CombatStateNormal, "execution ended");
        }
        if (resume) ResumeHandler();
    }

    // Undoes what BeginMirror did to the enemy's own look. On a corpse the colliders stay off.
    private void ShowEnemy()
    {
        _presentation?.Destroy();
        _presentation = null;
        _remoteFinisher = false;
        _remoteFinisherEnded = false;
        _enemy.IsStunt = false;
        if (!IsDead)
            foreach (Collider2D collider in _disabledColliders)
                if (collider != null) collider.enabled = true;
        _disabledColliders.Clear();
        if (_enemy.SpriteRenderer != null) _enemy.SpriteRenderer.enabled = true;
        RestoreAnimator();
    }

    private void RestoreAnimator()
    {
        Animator animator = _enemy.Animator;
        if (animator == null) return;
        animator.enabled = true;
        ResetTriggers(animator);
        animator.speed = 1f;
        if (animator.HasState(0, IdleStateHash)) animator.Play(IdleStateHash, 0, 0f);
    }

    private static void ResetTriggers(Animator animator)
    {
        foreach (AnimatorControllerParameter parameter in animator.parameters)
            if (parameter.type == AnimatorControllerParameterType.Trigger) animator.ResetTrigger(parameter.nameHash);
    }

    private void StopLoopingAudio()
    {
        try { SupportedEnemies[_enemy.GetType()]?.Invoke(_enemy); }
        catch (Exception ex) { Log($"could not stop its sounds: {ex.GetType().Name}: {ex.Message}"); }
    }

    // A handler's follower role is exactly an inert copy, and taking the authority role back restarts the AI.
    private void FreezeHandler()
    {
        _handlerFrozen = true;
        _handler.SetAuthority(false);
    }

    private void ResumeHandler()
    {
        _handlerFrozen = false;
        _handler.SetAuthority(_sync.IsAuthority);
    }

    // ---- Another player's finisher -------------------------------------------------------------

    internal void OnRemoteFinisher(string executor, byte side)
    {
        // Both players pressed at the same moment: each watches their own.
        if (IsDead || _remoteFinisher || (_window == Window.Native && _localFinisher)) return;
        if (_window == Window.Native) RemoveNativeWindow();
        if (_window == Window.Closed) BeginMirror(executor);
        if (_sync.IsAuthority) _owners.Add(executor);
        if (_presentation == null || !_presentation.StartFinisher(executor, (EntityOrientation)side)) return;
        _remoteFinisher = true;
        Log($"finisher by {executor}");
    }

    private void TickRemoteFinisher()
    {
        if (!_remoteFinisherEnded)
        {
            if (!_presentation.FinisherEnded()) return;
            _remoteFinisherEnded = true;
            _presentation.Destroy();
        }
        if (IsDead)
        {
            // As vanilla does when the finisher ends.
            _window = Window.Closed;
            UnityEngine.Object.Destroy(_enemy.gameObject);
        }
        else if (_sync.IsAuthority)
        {
            // The executor's copy is gone, but the kill never arrived (sent under an older authority).
            Log("finisher ended without its kill, committing it");
            _enemy.KillEntity();
        }
        // Follower: the death, or a snapshot without the window, decides.
    }

    // ---- Death ---------------------------------------------------------------------------------

    /// <summary>
    /// The enemy died by another player's hand, before the handler shows it. True when the execution is the
    /// whole presentation and the handler must not play its death.
    /// </summary>
    internal bool OnRemoteDeath()
    {
        switch (_window)
        {
            case Window.Native:
                if (_localFinisher)
                {
                    // Let the finisher this player already started play out; the death is no longer theirs.
                    _window = Window.Closed;
                    return true;
                }
                RemoveNativeWindow();
                return false;
            case Window.Mirror:
                if (_remoteFinisher) return true;
                EndMirror("enemy died", recovered: false, resume: false);
                return false;
            default:
                return false;
        }
    }

    // Takes the native prompt away and shows the enemy again, as Execution.Damage does.
    private void RemoveNativeWindow()
    {
        _window = Window.Closed;
        EntityExecution source = _enemy.GetComponentInChildren<EntityExecution>(true);
        GameObject prompt = source == null ? null : NativePrompt.Instance(source);
        if (prompt != null) UnityEngine.Object.Destroy(prompt);
        _enemy.IsStunt = false;
        _enemy.gameObject.layer = LayerMask.NameToLayer("Enemy");
        if (_enemy.Animator != null) _enemy.Animator.gameObject.SetActive(true);
        if (_enemy.SpriteRenderer != null) _enemy.SpriteRenderer.enabled = true;
        RestoreAnimator();
        Log("the local player's window was closed by another player");
    }

    internal void OnDestroy() => _presentation?.Destroy();

    private void Log(string what) =>
        SharedDiagnosticLogger.Info($"[ExecutionSync] {_enemy.GetType().Name} window {what} (authority={_sync.IsAuthority}, life={_enemy.CurrentLife:0.###})");

    // Private field: read only from here, so a failed lookup cannot break the class above.
    private static class NativePrompt
    {
        internal static readonly AccessTools.FieldRef<EntityExecution, GameObject> Instance =
            AccessTools.FieldRefAccess<EntityExecution, GameObject>("execution");
    }
}

/// <summary>The local player pressed an execution prompt. Use() runs once; the OnUse iterator must not be patched.</summary>
[HarmonyPatch(typeof(Interactable), nameof(Interactable.Use))]
internal static class EnemyExecutionFinisherPatch
{
    [HarmonyPrefix]
    private static void Prefix(Interactable __instance)
    {
        if (!(__instance is Execution execution) || !EnemySyncManager.IsConnected) return;
        EnemyExecutionSync.Find(execution.ExecutedEntity)?.OnLocalFinisher(execution);
    }
}
