using System;
using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Coop;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Shared part of the bosses that come after Ten Piedad (docs/devdocs/architecture/BOSS_REPLAY.md).
///
/// These bosses share one shape: when they are free they pick an attack and start its coroutine, and
/// the rest of the attack follows from three inputs: which attack, which player it aims at, and the
/// random numbers it draws. So only those three are sent. The scene authority announces every attack
/// it starts; followers never pick one, they start the announced attack with vanilla's own code.
/// <see cref="BossAim"/> points the attack at the same player on every copy and
/// <see cref="BossRandom"/> gives every copy the same random numbers. Each copy's attacks hit its own
/// player, as with the Warden.
///
/// Protocol: no new message. An attack is an EnemyPropEvent op 0 (authority only) with
/// index = sequence (11 bits), target player (12 bits), kind (8 bits).
///
/// Everything a single boss needs (its attack enum, its phases, its death) lives in its own handler.
/// </summary>
public abstract class BossReplayHandler : EnemySyncHandler
{
    /// <summary>Not an attack: the authority changed target in the middle of one.</summary>
    private const int KindRetarget = 255;
    // The first attack may arrive while this client still plays the room's intro.
    private const float ForceFirstAfter = 15f;
    private const int QueueLimit = 8;
    private const float SnapDistance = 0.05f;

    private struct Announced
    {
        internal int Index;
        internal Vector2 Data;
        internal float ReceivedAt;
        internal int Kind => Index & 0xFF;
        internal int TargetHash => (Index >> 8) & 0xFFF;
    }

    // Channel -> the handler whose fight is running. Perpetva fights beside Esdras on her own channel.
    private static readonly BossReplayHandler[] Active = new BossReplayHandler[2];

    private readonly List<Announced> _queue = new();
    private bool _isAuthority = true;
    private bool _replaying;
    private bool _replayedAny;
    private bool _wasFree;
    private bool _deathPlayed;
    private int _sequence;
    private int _seed;
    private int _targetHash = -1;
    private float _nextTargetLookup;
    private GameObject _candidate;
    private GameObject _target;

    // ---- What each boss supplies ----

    /// <summary>An attack is running (vanilla's MID_ACTION).</summary>
    protected abstract bool IsBusy { get; }

    /// <summary>The boss waits for its next attack (vanilla's AVAILABLE_FOR_ACTION).</summary>
    protected abstract bool IsFree { get; }

    /// <summary>
    /// This client's own intro is over; attacks that arrive earlier wait. Every intro ends by making
    /// the boss free, so by default the first time it is free ends the intro.
    /// </summary>
    protected virtual bool IntroPlayed => _wasFree;

    /// <summary>
    /// A follower lets its running attack finish before it starts the next one. If its copy is stuck
    /// for longer than this many seconds, the authority's fight wins and the attack starts anyway.
    /// </summary>
    protected virtual float ForceAfter => 5f;

    /// <summary>Start this attack with vanilla's own launch method.</summary>
    protected abstract void Launch(int kind);

    /// <summary>Vanilla's death presentation. Runs once per copy.</summary>
    protected abstract void PlayDeath();

    /// <summary>The hit flash, for hits made by other players.</summary>
    protected abstract void Flash();

    /// <summary>Vanilla's reaction to a hit (phase checks), for hits made by other players.</summary>
    protected virtual void ReactToHit() { }

    /// <summary>An answer to a player that cuts the running attack short, so it does not wait for it.</summary>
    protected virtual bool Interrupts(int kind) => false;

    /// <summary>Authority: an attack was just announced.</summary>
    protected virtual void OnAnnounced(int kind) { }

    /// <summary>Two numbers sent with each attack. Default: where the boss stands.</summary>
    protected virtual Vector2 AttackData => Enemy.transform.position;

    /// <summary>Follower: use <see cref="AttackData"/> before the attack starts.</summary>
    protected virtual void PrepareReplay(int kind, Vector2 data)
    {
        Transform body = Enemy.transform;
        if (Vector2.Distance(body.position, data) > SnapDistance)
            body.position = new Vector3(data.x, data.y, body.position.z);
    }

    /// <summary>This copy just became the authority.</summary>
    protected virtual void OnPromoted() { }

    /// <summary>Another player's reaction that has no hit behind it, sent with <see cref="SendReaction"/>.</summary>
    protected virtual void ApplyReaction(int reaction, Vector2 data, string playerName) { }

    /// <summary>0 for the boss of the room, 1 for a helper that fights beside it.</summary>
    protected virtual int Channel => 0;

    /// <summary>
    /// Vanilla queues some attacks when a phase starts. A follower never takes from that queue, so the
    /// replayed attack is taken out here: a copy that becomes the authority must not repeat it.
    /// </summary>
    protected static void Unqueue<T>(List<T> queue, T attack) => queue?.Remove(attack);

    // ---- Shared state ----

    protected bool IsDead => Enemy == null || Enemy.Status.Dead || _deathPlayed;
    protected bool IsAuthorityCopy => _isAuthority;
    internal bool IsFollowerCopy => !_isAuthority && EnemySyncManager.IsConnected;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    internal override bool OwnsEveryHit => true;
    // Attacks move the boss along the same path on every copy.
    internal override bool HoldsFollowerPosition => IsDead || IsBusy;

    protected override void OnAttach()
    {
        Active[Channel] = this;
        _sequence = UnityEngine.Random.Range(0, 0x7FF);
        _seed = 0;
    }

    private void OnDestroy()
    {
        if (Active[Channel] == this) Active[Channel] = null;
    }

    /// <summary>The fight whose target and random numbers this channel uses, or null in single-player.</summary>
    internal static BossReplayHandler Running(int channel)
    {
        BossReplayHandler handler = Active[channel];
        return handler != null && handler._seed != 0 && EnemySyncManager.IsConnected ? handler : null;
    }

    internal int Seed => _seed;
    /// <summary>Null after its death: what follows (executions, dialogue) is about the local player.</summary>
    internal GameObject AimTarget => _deathPlayed ? null : _target;

    // ---- Target ----

    internal override void SetTarget(GameObject target)
    {
        if (target != null) _candidate = target;
    }

    private static bool IsValidTarget(GameObject player) =>
        player != null && player.activeInHierarchy && CoopDeathManager.IsTargetable(player);

    // An attack keeps the player it was started at: every copy aims at the same one until it ends.
    private void UpdateAuthorityTarget()
    {
        if (_candidate == null || _candidate == _target) return;
        bool lost = !IsValidTarget(_target);
        if (IsBusy && !lost) return;
        _target = _candidate;
        if (IsBusy) Send(KindRetarget, Vector2.zero);
    }

    private void UpdateFollowerTarget()
    {
        if (_targetHash < 0 || Time.unscaledTime < _nextTargetLookup) return;
        _nextTargetLookup = Time.unscaledTime + 0.25f;
        GameObject player = FindPlayer(_targetHash);
        if (player != null) _target = player;
    }

    private static GameObject FindPlayer(int hash)
    {
        if (Core.Logic.Penitent != null && NameHash(Main.Multiplayer.PlayerName) == hash) return Core.Logic.Penitent.gameObject;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
            if (player != null && NameHash(player.PlayerName) == hash) return player.gameObject;
        return null;
    }

    private static int TargetHash(GameObject player)
    {
        OtherPlayerScript other = player == null ? null : player.GetComponent<OtherPlayerScript>();
        return NameHash(other == null ? Main.Multiplayer.PlayerName : other.PlayerName);
    }

    private static int NameHash(string name) => (int)(BossRandom.Hash(name ?? string.Empty) & 0xFFF);

    // ---- Authority: announce ----

    /// <summary>
    /// Called before vanilla starts an attack. False: this copy follows another player's fight, and
    /// the attack must not start here.
    /// </summary>
    internal bool AllowLaunch(int kind)
    {
        if (!EnemySyncManager.IsConnected || _replaying) return true;
        if (!_isAuthority) return false;
        if (IsDead) return true;
        if (_candidate != null) _target = _candidate;
        ApplyTarget();
        Send(kind, AttackData);
        OnAnnounced(kind);
        return true;
    }

    private void Send(int kind, Vector2 data)
    {
        _sequence = _sequence % 0x7FF + 1;
        int index = (_sequence << 20) | (TargetHash(_target) << 8) | kind;
        if (kind != KindRetarget) StartStream(index, data);
        EnemyPropSync.Send(Enemy, PropSpawned, index, data);
        SharedDiagnosticLogger.Info($"[BossSync] {Enemy.GetType().Name} sent kind={kind} sequence={_sequence} target={(_target == null ? "<none>" : _target.name)} data={data}");
    }

    private void StartStream(int index, Vector2 data)
    {
        _seed = (int)BossRandom.Mix(BossRandom.Mix((uint)index, BitConverter.ToUInt32(BitConverter.GetBytes(data.x), 0)),
            BitConverter.ToUInt32(BitConverter.GetBytes(data.y), 0));
        if (_seed == 0) _seed = 1;
        BossRandom.Restart(Channel);
    }

    /// <summary>Tell every other copy about something only this client saw (a parry, a shield hit).</summary>
    protected void SendReaction(int reaction, Vector2 data)
    {
        if (!EnemySyncManager.IsConnected || IsDead) return;
        EnemyPropSync.Send(Enemy, PropBroken, reaction, data);
        SharedDiagnosticLogger.Info($"[BossSync] {Enemy.GetType().Name} sent reaction={reaction} data={data}");
    }

    // ---- Follower: replay ----

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName)
    {
        if (IsDead) return;
        if (op == PropBroken)
        {
            SharedDiagnosticLogger.Info($"[BossSync] {Enemy.GetType().Name} reaction={index} from {sourcePlayerName}");
            ApplyReaction(index, position, sourcePlayerName);
            return;
        }
        if (op != PropSpawned || _isAuthority) return;
        Announced announced = new() { Index = index, Data = position, ReceivedAt = Time.time };
        if (announced.Kind == KindRetarget && _queue.Count == 0)
        {
            TakeTarget(announced.TargetHash);
            return;
        }
        if (_queue.Count >= QueueLimit) _queue.RemoveAt(0);
        _queue.Add(announced);
        RunQueue();
    }

    private void TakeTarget(int hash)
    {
        _targetHash = hash;
        _nextTargetLookup = 0f;
        UpdateFollowerTarget();
        ApplyTarget();
    }

    private void RunQueue()
    {
        while (_queue.Count > 0 && !IsDead)
        {
            Announced next = _queue[0];
            if (next.Kind == KindRetarget)
            {
                _queue.RemoveAt(0);
                TakeTarget(next.TargetHash);
                continue;
            }
            bool forced = Time.time - next.ReceivedAt > (_replayedAny ? ForceAfter : ForceFirstAfter);
            if (((IsBusy && !Interrupts(next.Kind)) || !IntroPlayed) && !forced) return;
            _queue.RemoveAt(0);
            _replayedAny = true;
            TakeTarget(next.TargetHash);
            StartStream(next.Index, next.Data);
            SharedDiagnosticLogger.Info($"[BossSync] {Enemy.GetType().Name} replaying kind={next.Kind} target={(_target == null ? "<none>" : _target.name)} waiting={_queue.Count} forced={forced}");
            _replaying = true;
            try
            {
                PrepareReplay(next.Kind, next.Data);
                Launch(next.Kind);
            }
            catch (Exception exception)
            {
                SharedDiagnosticLogger.Warn($"[BossSync] {Enemy.GetType().Name} could not replay kind={next.Kind}: {exception}");
            }
            finally { _replaying = false; }
            // One attack per frame: some launches only mark the boss busy a frame later.
            return;
        }
    }

    // ---- Shared sync component ----

    internal override void SetAuthority(bool authority)
    {
        bool promoted = authority && !_isAuthority;
        _isAuthority = authority;
        _queue.Clear();
        _targetHash = -1;
        if (promoted && !IsDead) OnPromoted();
    }

    internal override void OnSyncUpdate()
    {
        if (Enemy == null || !EnemySyncManager.IsConnected || IsDead) return;
        if (!_wasFree && IsFree) _wasFree = true;
        if (_isAuthority) UpdateAuthorityTarget();
        else
        {
            UpdateFollowerTarget();
            RunQueue();
        }
        ApplyTarget();
    }

    private void ApplyTarget()
    {
        if (_target != null && Enemy.Target != _target) Enemy.Target = _target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead || HoldsFollowerPosition) return;
        if (Enemy.Status.Orientation != (EntityOrientation)orientation) Enemy.SetOrientation((EntityOrientation)orientation);
    }

    // ---- Hits and death ----

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead) return;
        Flash();
        ReactToHit();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (Enemy == null || _deathPlayed) return;
        _queue.Clear();
        // OnDeath is what makes the BossFightManager end the fight (life bar, music, scene events).
        if (!Enemy.Status.Dead) Enemy.KillInstanteneously();
        DisableDamageArea();
        Core.Logic.CameraManager.ScreenEffectsManager.ScreenModeBW(0.5f);
        PlayDeath();
        _deathPlayed = true;
    }

    protected virtual void DisableDamageArea()
    {
        Gameplay.GameControllers.Enemies.Framework.Damage.EnemyDamageArea area =
            Enemy.GetComponentInChildren<Gameplay.GameControllers.Enemies.Framework.Damage.EnemyDamageArea>();
        if (area != null && area.DamageAreaCollider != null) area.DamageAreaCollider.enabled = false;
    }

    /// <summary>
    /// Vanilla's own death method is starting (a local killing hit, or <see cref="PlayDeath"/>).
    /// False when this copy already played it.
    /// </summary>
    internal bool AllowDeath()
    {
        if (_deathPlayed) return false;
        _deathPlayed = true;
        _queue.Clear();
        return true;
    }
}
