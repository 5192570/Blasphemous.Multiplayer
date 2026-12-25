using System;
using Blasphemous.Multiplayer.Client.Network;
using System.Collections.Generic;
using Blasphemous.ModdingAPI;
using Blasphemous.Multiplayer.Client.Coop;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>Shared authority, snapshot publication, and interpolation for supported enemies.</summary>
public sealed class EnemySync : MonoBehaviour
{
    private const float SnapshotInterval = 0.08f;
    private const float SnapshotHeartbeatInterval = 0.5f;
    private const float SnapshotPositionEpsilonSqr = 0.0001f;
    private const float IdentityRefreshInterval = 0.5f;
    private const float PeerSnapshotTimeout = 1f;

    private EnemySyncHandler _handler;
    private Enemy _enemy;
    private Animator _alwaysAnimateAnimator;
    private string _sceneName;
    private string _spawnPointId;
    private int _generation;
    private float _nextSnapshot;
    private float _nextIdentityRefresh;
    private bool _isAuthority;
    private bool _authorityInitialized;
    internal bool IsAuthority => _isAuthority;
    // True only once authority has been decided and it is not this client.
    internal bool IsFollower => _authorityInitialized && !_isAuthority;
    internal Enemy Enemy => _enemy;
    /// <summary>The shared execution window; null for enemies that are not on it.</summary>
    internal EnemyExecutionSync Execution { get; private set; }
    private bool IsExecutionWindowOpen => Execution != null && Execution.IsWindowOpen;
    private bool _hasSnapshot;
    private long _authorityEpoch = -1;
    private long _lastSnapshotRevision = -1;
    private int _lastPeerSnapshotGeneration = -1;
    private float _lastPeerSnapshot = float.NegativeInfinity;
    private Vector3 _targetPosition;
    private GameObject _committedTarget;
    private float _targetCommitmentUntil;
    private bool _loggedFirstPeerSnapshot;
    private string _lastAuthorityDiagnosticState;
    private float _nextAuthorityDiagnostic;

    // Last snapshot actually transmitted by this authority copy. Unchanged
    // snapshots are suppressed (see Update): a dormant enemy costs one
    // heartbeat per SnapshotHeartbeatInterval instead of 12.5 packets/second.
    private bool _hasSentSnapshot;
    private float _lastSnapshotSentTime = float.NegativeInfinity;
    private Vector3 _lastSentPosition;
    private byte _lastSentOrientation;
    private byte _lastSentState;
    private byte _lastSentSpecialState;
    private bool _lastSentWalking;
    private float _lastSentHealth;

    internal void Attach(EnemySyncHandler handler)
    {
        if (handler == null || handler.Enemy == null) return;
        _handler = handler;
        if (_enemy != handler.Enemy) Execution = EnemyExecutionSync.Create(this, handler);
        _enemy = handler.Enemy;
        RefreshIdentity();
    }

    private void OnDestroy() => Execution?.OnDestroy();

    private void Update()
    {
        if (_enemy == null || _handler == null) return;

        // Synced enemy logic can depend on animation state callbacks, even when
        // a remote player is outside the authority's camera. Retry if the
        // animator is not initialized yet and handle a replaced reference.
        Animator animator = _enemy.Animator;
        if (animator != null && animator != _alwaysAnimateAnimator)
        {
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _alwaysAnimateAnimator = animator;
        }

        _handler.OnSyncUpdate();
        Execution?.Tick();
        if (Main.Multiplayer == null || Main.Multiplayer.NetworkManager == null || !Main.Multiplayer.NetworkManager.IsConnected)
        {
            SetAuthority(true);
            return;
        }

        // Identity is static for the lifetime of a spawned enemy, so once it has
        // resolved there is nothing to re-resolve. Only unresolved enemies keep
        // retrying (attach can race the spawn point's SpawnedEnemy assignment).
        if ((string.IsNullOrEmpty(_sceneName) || string.IsNullOrEmpty(_spawnPointId) || _generation < 0) &&
            Time.unscaledTime >= _nextIdentityRefresh)
        {
            _nextIdentityRefresh = Time.unscaledTime + IdentityRefreshInterval;
            RefreshIdentity();
        }
        if (string.IsNullOrEmpty(_sceneName) || string.IsNullOrEmpty(_spawnPointId) || _generation < 0) return;

        if (!SceneAuthorityState.TryGet(_sceneName, out string hostName, out long epoch) || string.IsNullOrEmpty(hostName))
        {
            _authorityEpoch = -1;
            SetAuthority(false);
            LogAuthorityContextIfChanged();
            return;
        }

        bool epochChanged = _authorityEpoch != epoch;
        _authorityEpoch = epoch;
        if (epochChanged) _hasSentSnapshot = false;
        SetAuthority(string.Equals(Main.Multiplayer.PlayerName, hostName, StringComparison.Ordinal));
        if (epochChanged && !_isAuthority) ResetFollowerSnapshotBaseline("authority epoch changed");
        // A new authority namespace invalidates presentation copied from the previous one.
        if (epochChanged)
        {
            _handler.OnAuthorityContextChanged("authority epoch changed");
            Execution?.OnEpochChanged();
        }
        LogAuthorityContextIfChanged();
        if (_isAuthority)
        {
            if (!IsExecutionWindowOpen) UpdateTarget();
            if (Time.unscaledTime >= _nextSnapshot)
            {
                _nextSnapshot = Time.unscaledTime + SnapshotInterval;

                Vector3 position = _enemy.transform.position;
                byte orientation = (byte)_enemy.Status.Orientation;
                byte state = (byte)_enemy.entityCurrentState;
                byte specialState = IsExecutionWindowOpen ? EnemyExecutionSync.WindowSpecialState : _handler.SpecialState;
                bool walking = _handler.IsWalking;
                float currentHealth = _enemy.Stats.Life.Current;

                // Suppress snapshots in which nothing a follower can observe has
                // changed. Moving or acting enemies still send at the full rate
                // (per-tick displacement while moving far exceeds the epsilon);
                // dormant enemies fall back to the heartbeat so followers can
                // still tell the authority is publishing.
                bool changed = !_hasSentSnapshot ||
                    (position - _lastSentPosition).sqrMagnitude > SnapshotPositionEpsilonSqr ||
                    orientation != _lastSentOrientation ||
                    state != _lastSentState ||
                    specialState != _lastSentSpecialState ||
                    walking != _lastSentWalking ||
                    currentHealth != _lastSentHealth;
                bool heartbeatDue = Time.unscaledTime - _lastSnapshotSentTime >= SnapshotHeartbeatInterval;
                if (changed || heartbeatDue)
                {
                    long snapshotRevision = EnemyDeathSyncManager.GetRevision(_sceneName, _spawnPointId, _generation, _authorityEpoch);
                    if (EnemyDiagnostics.IsVerbose(_enemy))
                        SharedDiagnosticLogger.Info($"[EnemySnapshotDiag] Send enemy={_enemy.GetType().Name}, scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, epoch={_authorityEpoch}, revision={snapshotRevision}, specialState={specialState}, time={Time.realtimeSinceStartup:0.000}");
                    Main.Multiplayer.NetworkManager.SendEnemyPosition(_sceneName, _spawnPointId, _generation, _authorityEpoch, snapshotRevision, position,
                        orientation, state, specialState, walking, currentHealth);

                    _hasSentSnapshot = true;
                    _lastSnapshotSentTime = Time.unscaledTime;
                    _lastSentPosition = position;
                    _lastSentOrientation = orientation;
                    _lastSentState = state;
                    _lastSentSpecialState = specialState;
                    _lastSentWalking = walking;
                    _lastSentHealth = currentHealth;
                }
            }
        }
        else if (!_isAuthority)
        {
            if (EnemyDeathSyncManager.TryTakePendingRemoteHealth(_enemy, _generation, out float pendingHealth))
                ApplyHealth(pendingHealth);
            if (!_hasSnapshot || _handler.HoldsFollowerPosition) return;
            float blend = 1f - Mathf.Exp(-18f * Time.deltaTime);
            _enemy.transform.position = Vector3.Lerp(_enemy.transform.position, _targetPosition, blend);
        }
    }

    internal bool NotePeerSnapshot(int generation, long revision)
    {
        if (generation != _generation)
        {
            SharedDiagnosticLogger.Warn($"[EnemySyncDiag] Ignored peer snapshot for different generation scene={_sceneName}, spawn={_spawnPointId}, localGeneration={_generation}, packetGeneration={generation}");
            return false;
        }
        if (revision < _lastSnapshotRevision)
        {
            SharedDiagnosticLogger.Warn($"[EnemyRevision] Ignored stale snapshot scene={_sceneName}, spawn={_spawnPointId}, generation={generation}, packetRevision={revision}, localRevision={_lastSnapshotRevision}");
            return false;
        }
        _lastSnapshotRevision = revision;

        bool firstSnapshot = !_loggedFirstPeerSnapshot;
        bool peerWasStale = Time.unscaledTime - _lastPeerSnapshot >= PeerSnapshotTimeout;
        _lastPeerSnapshotGeneration = generation;
        _lastPeerSnapshot = Time.unscaledTime;
        if (firstSnapshot || peerWasStale)
        {
            _loggedFirstPeerSnapshot = true;
            SharedDiagnosticLogger.Info($"[EnemySyncDiag] {(firstSnapshot ? "First" : "Resumed")} peer snapshot scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, localPlayer={Main.Multiplayer?.PlayerName}, enemyInstance={_enemy?.GetInstanceID()}");
        }
        return true;
    }

    internal void ApplySnapshot(Vector3 position, byte orientation, byte state, byte specialState, bool walking, float currentHealth)
    {
        if (_isAuthority || _enemy == null || _handler == null) return;
        bool verboseSnapshot = EnemyDiagnostics.IsVerbose(_enemy);
        if (verboseSnapshot)
            SharedDiagnosticLogger.Info($"[EnemySnapshotDiag] Receive/apply enemy={_enemy.GetType().Name}, scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, epoch={_authorityEpoch}, revision={_lastSnapshotRevision}, incomingSpecialState={specialState}, localSpecialStateBefore={_handler.SpecialState}, time={Time.realtimeSinceStartup:0.000}");
        if (Execution == null || !Execution.FilterSnapshot(specialState))
        {
            _handler.ApplySnapshot(orientation, state, walking);
            _handler.ApplySpecialState(specialState, GetPreferredAuthorityName());
        }
        if (verboseSnapshot)
            SharedDiagnosticLogger.Info($"[EnemySnapshotDiag] Applied enemy={_enemy.GetType().Name}, scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, epoch={_authorityEpoch}, revision={_lastSnapshotRevision}, incomingSpecialState={specialState}, localSpecialStateAfter={_handler.SpecialState}, time={Time.realtimeSinceStartup:0.000}");
        ApplyHealth(currentHealth);
        _targetPosition = position;
        _hasSnapshot = true;
    }

    private void ApplyHealth(float currentHealth)
    {
        if (_enemy == null || currentHealth <= 0f || float.IsNaN(currentHealth) || float.IsInfinity(currentHealth)) return;
        float maximumHealth = _enemy.Stats.Life.Final;
        if (maximumHealth > 0f) _enemy.SetHealth(Mathf.Min(currentHealth, maximumHealth));
    }

    internal void RefreshIdentity()
    {
        string previousIdentity = _sceneName + "::" + _spawnPointId + "::" + _generation;
        if (EnemyDeathSyncManager.TryGetSyncIdentity(_enemy, out string scene, out string spawn, out int generation))
        {
            _sceneName = scene; _spawnPointId = spawn; _generation = generation;
        }
        else
        {
            _sceneName = null; _spawnPointId = null; _generation = -1;
        }
        string currentIdentity = _sceneName + "::" + _spawnPointId + "::" + _generation;
        if (previousIdentity != currentIdentity)
        {
            // A new identity is a new incarnation: followers must not keep posing
            // it from the previous one's snapshots, and an authority copy must
            // publish a fresh first snapshot for it.
            _hasSentSnapshot = false;
            if (!_isAuthority) ResetFollowerSnapshotBaseline("enemy identity changed");
        }
    }

 
    private string GetPreferredAuthorityName()
    {
        if (Main.Multiplayer == null || string.IsNullOrEmpty(Main.Multiplayer.PlayerName)) return "<unknown>";
        if (SceneAuthorityState.TryGet(_sceneName, out string hostName, out _) && !string.IsNullOrEmpty(hostName))
            return hostName;
        return "<unassigned>";
    }

    private string DescribePeers()
    {
        if (Main.Multiplayer == null) return "<offline>";
        List<string> peers = new List<string>();
        foreach (PlayerStatus player in Main.Multiplayer.OtherPlayerManager.AllConnectedPlayers)
        {
            if (player == null) continue;
            peers.Add($"{player.Name}@{player.CurrentScene}");
        }
        return peers.Count == 0 ? "<none>" : string.Join(";", peers.ToArray());
    }

    private void LogAuthorityContextIfChanged()
    {
        if (Time.unscaledTime < _nextAuthorityDiagnostic) return;
        _nextAuthorityDiagnostic = Time.unscaledTime + 0.25f;

        string localName = Main.Multiplayer == null ? "<offline>" : Main.Multiplayer.PlayerName;
        string preferredName = Main.Multiplayer == null ? "<offline>" : GetPreferredAuthorityName();
        bool peerPublishing = _lastPeerSnapshotGeneration == _generation && Time.unscaledTime - _lastPeerSnapshot < PeerSnapshotTimeout;
        // The peer list is deliberately NOT part of the change key: it contains
        // peer scene names, so any peer travelling re-logged the identical
        // authority state once per synced enemy. Peers are still printed.
        string state = $"local={localName}|preferred={preferredName}|authority={_isAuthority}|epoch={_authorityEpoch}|peerPublishing={peerPublishing}";
        if (state == _lastAuthorityDiagnosticState) return;

        _lastAuthorityDiagnosticState = state;
        SharedDiagnosticLogger.Info($"[EnemySyncDiag] Authority context changed scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, enemyInstance={_enemy?.GetInstanceID()}, {state}, peers={DescribePeers()}");
    }

 
    private void SetAuthority(bool authority)
    {
        if (_authorityInitialized && _isAuthority == authority) return;
        _authorityInitialized = true;
        _isAuthority = authority;
        Execution?.OnAuthorityChanging();
        _handler.SetAuthority(authority);
        Execution?.OnAuthorityChanged();
        _committedTarget = null;
        _targetCommitmentUntil = 0f;
        if (authority)
        {
            _hasSnapshot = false;
            _hasSentSnapshot = false;
        }
        else ResetFollowerSnapshotBaseline("authority role changed");
        string localName = Main.Multiplayer == null ? "<offline>" : Main.Multiplayer.PlayerName;
        string preferredName = Main.Multiplayer == null ? "<offline>" : GetPreferredAuthorityName();
        bool peerPublishing = _lastPeerSnapshotGeneration == _generation && Time.unscaledTime - _lastPeerSnapshot < PeerSnapshotTimeout;
        SharedDiagnosticLogger.Info($"[EnemySyncDiag] Authority transition scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, enemyInstance={_enemy?.GetInstanceID()}, localPlayer={localName}, preferredPlayer={preferredName}, epoch={_authorityEpoch}, result={(authority ? "LOCAL" : "FOLLOWER")}, peerPublishing={peerPublishing}, peerSnapshotAge={(peerPublishing ? (Time.unscaledTime - _lastPeerSnapshot).ToString("0.000") : "stale")}, peers={DescribePeers()}");
    }

    /// <summary>
    /// Authority: commit to a player the enemy's own sensors picked (RemoteTriggerSensorBridge), so
    /// the tree's saved target and Enemy.Target name the same player.
    /// </summary>
    // Co-op reach rule (EnemyReach): only players this close can pull the enemy away from one it
    // cannot reach (the vanilla new flagellant gives up a chase beyond 10).
    private const float ReachSwitchRange = 10f;
    private const float ReachCacheDuration = 0.25f;
    private readonly Dictionary<int, KeyValuePair<float, bool>> _reachCache = new();

    /// <summary>Whether this enemy can walk to the player (cached briefly; true when the rule is off).</summary>
    internal bool CanReach(GameObject player)
    {
        if (player == null || !_handler.PrefersReachableTargets) return true;
        int id = player.GetInstanceID();
        if (_reachCache.TryGetValue(id, out KeyValuePair<float, bool> cached) && Time.unscaledTime < cached.Key) return cached.Value;
        bool reachable = EnemyReach.CanReach(_enemy, player.transform.position);
        _reachCache[id] = new KeyValuePair<float, bool>(Time.unscaledTime + ReachCacheDuration, reachable);
        return reachable;
    }

    internal bool UsesReachRule => _handler.PrefersReachableTargets;

    /// <summary>The enemy's back is to the player (it faces the other way).</summary>
    internal bool FacesAwayFrom(GameObject player)
    {
        if (player == null) return false;
        bool playerRight = player.transform.position.x >= _enemy.transform.position.x;
        return playerRight != (_enemy.Status.Orientation == EntityOrientation.Right);
    }

    /// <summary>
    /// Sensor bridge: the sensors picked <paramref name="sensed"/>, but the enemy cannot reach them
    /// while it can reach the committed player nearby. Keep the committed one.
    /// </summary>
    internal bool KeepsReachableOver(GameObject sensed, GameObject committed)
    {
        if (!_isAuthority || !_handler.PrefersReachableTargets || sensed == null || committed == null || sensed == committed) return false;
        if (!committed.activeInHierarchy || !IsAvailableTarget(committed)) return false;
        if (Vector2.Distance(_enemy.transform.position, committed.transform.position) > ReachSwitchRange) return false;
        return !CanReach(sensed) && CanReach(committed);
    }

    internal void CommitSensedTarget(GameObject player)
    {
        if (!_isAuthority || player == null || !player.activeInHierarchy || _committedTarget == player) return;
        _committedTarget = player;
        _handler.SetTarget(player);
        _targetCommitmentUntil = Time.unscaledTime + _handler.TargetCommitmentDuration;
    }

    private void UpdateTarget()
    {
        if (Core.Logic.Penitent == null) return;

        // Keep enforcing a valid target during the commitment window so the
        // enemy's own AI cannot silently replace it between sync updates.
        if (_committedTarget != null &&
            _committedTarget.activeInHierarchy &&
            Time.unscaledTime < _targetCommitmentUntil &&
            IsAvailableTarget(_committedTarget) &&
            // Reach rule: no commitment to a player it cannot walk to. Choose again now, so it turns to a
            // reachable player before its next attack instead of winding up at the ledge.
            (!_handler.PrefersReachableTargets || CanReach(_committedTarget)))
        {
            _handler.SetTarget(_committedTarget);
            return;
        }

        // Downed players are not targets.
        GameObject nearest = CoopDeathManager.IsTargetable(Core.Logic.Penitent.gameObject) ? Core.Logic.Penitent.gameObject : null;
        float nearestDistance = nearest == null ? float.MaxValue : Vector2.Distance(_enemy.transform.position, nearest.transform.position);
        bool reachRule = _handler.PrefersReachableTargets && Main.Multiplayer.OtherPlayerManager.AllActivePlayers.Count > 0;
        GameObject nearestReachable = null;
        float nearestReachableDistance = ReachSwitchRange;
        if (reachRule && nearest != null && nearestDistance <= ReachSwitchRange && CanReach(nearest)) { nearestReachable = nearest; nearestReachableDistance = nearestDistance; }
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player == null || !player.gameObject.activeInHierarchy || !player.IsTargetable) continue;
            float distance = Vector2.Distance(_enemy.transform.position, player.transform.position);
            if (distance < nearestDistance) { nearestDistance = distance; nearest = player.gameObject; }
            if (reachRule && distance <= nearestReachableDistance && CanReach(player.gameObject))
            {
                nearestReachableDistance = distance;
                nearestReachable = player.gameObject;
            }
        }

        // Co-op: go for the nearest player it can walk to; with nobody reachable, the nearest (vanilla).
        GameObject chosen = nearestReachable != null ? nearestReachable : nearest;
        if (chosen == null || !chosen.activeInHierarchy) return;
        if (_committedTarget != chosen)
        {
            GameObject previous = _committedTarget;
            _committedTarget = chosen;
            _handler.SetTarget(chosen);
            // Leaving a player it could not reach: turn to the new one, so its own senses take over
            // (the tree's sensors or vision cone face forward). User-approved step beyond vanilla senses.
            if (nearestReachable != null && previous != null && previous.activeInHierarchy && !CanReach(previous))
                TurnToward(chosen, previous);
        }
        _targetCommitmentUntil = Time.unscaledTime + _handler.TargetCommitmentDuration;
    }

    internal void TurnToward(GameObject target, GameObject previous)
    {
        if (!_isAuthority || target == null || previous == null || _enemy.Status.Dead || _enemy.IsAttacking) return;
        EntityOrientation facing = target.transform.position.x >= _enemy.transform.position.x ? EntityOrientation.Right : EntityOrientation.Left;
        if (_enemy.Status.Orientation == facing) return;
        _enemy.SetOrientation(facing);
        SharedDiagnosticLogger.Info($"[EnemyTargetDiag] {_enemy.GetType().Name} cannot reach {previous.name}, turns to {target.name}");
    }

    internal void NotifyNativeAttackStarted()
    {
        if (_enemy == null || Main.Multiplayer == null || Main.Multiplayer.NetworkManager == null)
            return;
        if (!_isAuthority)
        {
            SharedDiagnosticLogger.Warn($"[EnemyAttackSyncDiag] Native {_enemy.GetType().Name} attack observed but NOT SENT: local player is follower scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, enemyInstance={_enemy.GetInstanceID()}, localPlayer={Main.Multiplayer.PlayerName}, preferredPlayer={GetPreferredAuthorityName()}, peers={DescribePeers()}");
            return;
        }

        byte orientation = (byte)_enemy.Status.Orientation;
        SharedDiagnosticLogger.Info($"[EnemyAttackSync] Sending {_enemy.GetType().Name} attack scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, orientation={orientation}");
        if (_authorityEpoch < 0)
        {
            SharedDiagnosticLogger.Warn($"[EnemyAttackSyncDiag] Attack not sent: scene authority assignment unavailable scene={_sceneName}, spawn={_spawnPointId}");
            return;
        }
        Main.Multiplayer.NetworkManager.SendEnemyAttack(_sceneName, _spawnPointId, _generation, _authorityEpoch,
            EnemyDeathSyncManager.GetRevision(_sceneName, _spawnPointId, _generation, _authorityEpoch), orientation);
    }

    internal bool IsExpectedAuthority(string playerName, long packetEpoch)
    {
        if (string.IsNullOrEmpty(playerName) || string.IsNullOrEmpty(_sceneName) || Main.Multiplayer == null ||
            !SceneAuthorityState.TryGet(_sceneName, out string expectedHost, out long currentEpoch))
            return false;

        bool accepted = packetEpoch == currentEpoch && string.Equals(expectedHost, playerName, StringComparison.Ordinal);
        if (!accepted)
            SharedDiagnosticLogger.Warn($"[EnemyAttackSyncDiag] Authority sender mismatch scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, sender={playerName}, expected={expectedHost}, packetEpoch={packetEpoch}, currentEpoch={currentEpoch}, localPlayer={Main.Multiplayer.PlayerName}, peers={DescribePeers()}, localIsAuthority={_isAuthority}");
        return accepted;
    }

    private bool IsAvailableTarget(GameObject target)
    {
        if (!CoopDeathManager.IsTargetable(target)) return false;
        if (Core.Logic.Penitent != null && Core.Logic.Penitent.gameObject == target) return true;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player != null && player.gameObject == target && player.gameObject.activeInHierarchy) return true;
        }
        return false;
    }

    private void ResetFollowerSnapshotBaseline(string reason)
    {
        _hasSnapshot = false;
        _lastSnapshotRevision = -1;
        _lastPeerSnapshotGeneration = -1;
        _lastPeerSnapshot = float.NegativeInfinity;
        _targetPosition = _enemy == null ? Vector3.zero : _enemy.transform.position;
        SharedDiagnosticLogger.Info($"[EnemyRevision] Reset follower snapshot baseline: {reason}, scene={_sceneName}, spawn={_spawnPointId}, generation={_generation}, epoch={_authorityEpoch}");
    }
}
