using System.Collections.Generic;
using System.IO;
using System.Text;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Blasphemous.Multiplayer.Common.Enums;
using Framework.FrameworkCore;
using Framework.Managers;
using HarmonyLib;
using Rewired;
using Tools.Level;
using Tools.Level.Interactables;
using UnityEngine;
using PenitentEntity = Gameplay.GameControllers.Penitent.Penitent;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>
/// Player death online (docs/devdocs/architecture/DEATH.md). A death that leaves a body is stopped
/// before the game marks the Penitent dead, so none of vanilla's death listeners run, and the player
/// is "downed" until revived, giving up, or the server declares a game over. Giving up, and deaths
/// with no body, run the vanilla death without the world reset ("self-resurrection").
/// </summary>
public class CoopDeathManager
{
    private const string Blocker = "COOP_DOWNED";
    internal const int InteractAction = 8;
    private const float ReviveRangeX = 1.8f;
    private const float ReviveRangeY = 1.5f;
    private const float ProgressSendInterval = 0.15f;
    private const float ReviveGraceSeconds = 2f;
    // A body killed in mid-air takes its pose once it lands, or after this long.
    private const float MaxAirSeconds = 3f;

    public bool Downed { get; private set; }
    public bool Stuck { get; private set; }

    // Set by the trap, free-fall and pause-menu patches around the kill they cause.
    internal bool BodylessKill;
    internal bool IntentionalKill;
    // Set while "kill player prieudieu" runs.
    internal bool ForcedRespawn;

    private bool _releasing;
    private bool _dropTears;
    private bool _keepWorld;
    private bool _respawnHeld;
    private int _chargesUsed;

    private float _downedTime;
    private bool _bossFight;
    // Normalized time of the held last frame of a death.
    private const float HeldTime = 0.98f;
    private const float HurtSettleSeconds = 1f;
    private bool _poseHeld;
    private int _deathState;
    private readonly DeathAnimationPlayer _rising = new DeathAnimationPlayer();
    // The teammate this player last revived, to show them getting up.
    private string _revivedName;
    private float _nextBossCheck;
    private bool _giveUpArmed;
    private float _graceUntil;

    // This player downed: progress of a teammate's revive, as they report it.
    private string _reviverName;
    private float _incomingProgress;
    private float _incomingUntil;

    // This player reviving a teammate.
    private string _targetName;
    private float _progress;
    private float _lastAdvance;
    private float _nextProgressSend;
    private int _sentPercent;
    private bool _reviving;

    public float GiveUpProgress { get; private set; }

    private const float RefusalRepeatSeconds = 3f;
    private float _nextRefusal;

    // Following a teammate into a boss room.
    private string _followScene;
    private string _followTarget;
    private bool _following;

    // Where to put a player who fell during a boss fight: nobody leaves the room by dying.
    private Vector3 _safePosition;
    private bool _hasSafePosition;
    private bool _recover;

    private Config.DeathSettings Settings => Main.Multiplayer.config.deathSettings;
    public int ChargesLeft => Mathf.Max(0, Settings.selfResurrectCharges - _chargesUsed);
    public bool CanGiveUp => Downed && !_bossFight;

    public string ReviveTargetName => _targetName;
    public float ReviveProgress => _progress;
    public bool Reviving => _reviving;
    public string ReviverName => Time.unscaledTime < _incomingUntil ? _reviverName : null;
    public float IncomingProgress => _incomingProgress;

    /// <summary>Enemies ignore downed players, local and remote.</summary>
    internal static bool IsTargetable(GameObject player)
    {
        if (player == null || Main.Multiplayer == null || Main.Multiplayer.CoopDeathManager == null) return true;
        if (Core.Logic.Penitent != null && player == Core.Logic.Penitent.gameObject)
            return !Main.Multiplayer.CoopDeathManager.Downed;
        OtherPlayerScript other = player.GetComponent<OtherPlayerScript>();
        return other == null || other.IsTargetable;
    }

    private static bool IsExcludedMode() =>
        Core.GameModeManager.IsCurrentMode(GameModeManager.GAME_MODES.BOSS_RUSH) ||
        Core.GameModeManager.IsCurrentMode(GameModeManager.GAME_MODES.DEMAKE) ||
        Core.Events.AreInMiriamLevel();

    // The co-op rules replace vanilla death only while a teammate is actually in the game.
    private bool RulesApply()
    {
        if (!Settings.enabled || !Main.Multiplayer.NetworkManager.IsConnected || IsExcludedMode()) return false;
        foreach (PlayerStatus player in Main.Multiplayer.OtherPlayerManager.AllConnectedPlayers)
            if (player.LifeState != PlayerLifeState.Absent) return true;
        return false;
    }

    /// <summary>
    /// Called before the local Penitent is killed. Returns true when the vanilla death should run.
    /// </summary>
    internal bool OnKill(PenitentEntity penitent)
    {
        if (_releasing || penitent.Status.Dead) return true;

        string route = BodylessKill ? "no body" : IntentionalKill ? "menu reset" : "damage";
        if (ForcedRespawn && (Downed || RulesApply()))
        {
            // Straight to the shrine: no charge spent and the world kept.
            if (Downed) StandBody(penitent);
            _keepWorld = true;
            SendState();
            Log("forced respawn at the shrine");
            return true;
        }
        if (Downed)
        {
            if (BodylessKill && _bossFight && _hasSafePosition)
            {
                _recover = true;
                penitent.Stats.Life.Current = 1f;
                return false;
            }
            if (!BodylessKill && !(IntentionalKill && !_bossFight))
            {
                penitent.Stats.Life.Current = 1f;
                return false;
            }
            // The body fell into a pit or onto spikes, or the player reset from a menu.
            Log($"downed body given up ({route})");
            StandBody(penitent);
            BeginSelfResurrection();
            return true;
        }

        if (!RulesApply()) return true;

        _bossFight = IsInBossRoom();
        if (BodylessKill && _bossFight && _hasSafePosition)
        {
            // In a boss room there is no leaving: the body is brought back and waits for a revive.
            _recover = true;
        }
        else if (BodylessKill || (IntentionalKill && !_bossFight))
        {
            Log($"death ({route}), charges={ChargesLeft}");
            BeginSelfResurrection();
            return true;
        }

        GoDown(penitent);
        Log($"downed ({route}), bossFight={_bossFight}, grounded={penitent.Status.IsGrounded}");
        return false;
    }

    /// <summary>After a trap that killed in a boss room: undo what the trap did around the kill.</summary>
    internal void RecoverBody(object trap)
    {
        if (!_recover) return;
        _recover = false;
        PenitentEntity penitent = Core.Logic.Penitent;
        if (penitent == null) return;
        penitent.IsImpaled = false;
        if (penitent.PlatformCharacterController != null) penitent.PlatformCharacterController.enabled = true;
        penitent.Teleport(_safePosition);
        Core.Logic.CameraManager.ProCamera2D.FollowVertical = true;
        if (trap is FreeFallSensor sensor) sensor.enabled = true;
        else if (trap is Gameplay.GameControllers.Entities.CheckTrap check)
        {
            Traverse.Create(check).Property("DeathBySpike").SetValue(false);
            Traverse.Create(check).Property("DeathByFall").SetValue(false);
        }
        Log("body recovered from a pit or spikes in a boss room");
    }

    private static bool IsInBossRoom() => BossRooms.IsFightRunning() || BossRooms.IsLive(BossRooms.CurrentScene);

    #region Boss room entry

    private const float DoorRangeX = 3f;
    private const float DoorRangeY = 2f;
    private const float EnterHoldSeconds = 1.5f;
    private const float FollowDelaySeconds = 1.5f;

    // The player connected longest, as the server says. Only they start a boss fight.
    private string _hostName;
    private Door[] _bossDoors = new Door[0];
    private Interactable _bossPortal;
    private float _nextDoorScan;
    private float _nextEntry;
    private float _followAfter;

    public string HostName => _hostName;
    public bool IsHost => _hostName == Main.Multiplayer.PlayerName;
    /// <summary>The boss room whose entrance the player is standing at, or null.</summary>
    public string PromptScene { get; private set; }
    private string _promptDoor;
    public bool PromptReady { get; private set; }
    public float EnterProgress { get; private set; }

    internal bool EntryRulesApply => LockApplies();

    private bool LockApplies() =>
        RulesApply() && !_following && Core.LevelManager.currentLevel != null;

    // Everyone in the game is standing here, or already in the boss room.
    private static bool EveryoneReady(string target)
    {
        string here = BossRooms.CurrentScene;
        foreach (PlayerStatus player in Main.Multiplayer.OtherPlayerManager.AllConnectedPlayers)
        {
            if (player.LifeState == PlayerLifeState.Absent) continue;
            if (player.LifeState != PlayerLifeState.Alive) return false;
            if (player.CurrentScene != here && player.CurrentScene != target) return false;
        }
        return true;
    }

    /// <summary>A live boss door never opens by itself: the host starts the fight from the prompt.</summary>
    internal bool AllowDoor(Door door)
    {
        if (!LockApplies() || door == null || string.IsNullOrEmpty(door.targetScene)) return true;

        // No walking out of a fight.
        if (BossRooms.IsFightRunning() && door.targetScene != BossRooms.CurrentScene)
        {
            KeepOutside(door);
            if (Time.unscaledTime >= _nextRefusal)
            {
                _nextRefusal = Time.unscaledTime + RefusalRepeatSeconds;
                Main.Multiplayer.NotificationManager.DisplayNotification(Main.Multiplayer.LocalizationHandler.Localize("bossfight"));
            }
            return false;
        }
        if (!BossRooms.IsLive(door.targetScene)) return true;
        KeepOutside(door);
        if (BossRooms.IsClosed(door.targetScene) && Time.unscaledTime >= _nextRefusal)
        {
            _nextRefusal = Time.unscaledTime + RefusalRepeatSeconds;
            Log($"door to {door.targetScene} refused: this boss is closed (openClosedBosses)");
            Main.Multiplayer.NotificationManager.DisplayNotification(Main.Multiplayer.LocalizationHandler.Localize("bossclosed"));
        }
        return false;
    }

    // A walk-through edge asks every frame: keep the player on the near side of it.
    private static void KeepOutside(Door door)
    {
        if (door.autoEnter && door.spawnPoint != null && Core.Logic.Penitent != null)
            Core.Logic.Penitent.Teleport(door.spawnPoint.position);
    }

    private void UpdatePrompt(PenitentEntity penitent)
    {
        if (Time.unscaledTime >= _nextDoorScan)
        {
            _nextDoorScan = Time.unscaledTime + 1f;
            List<Door> doors = new();
            foreach (Door door in Object.FindObjectsOfType<Door>())
                if (BossRooms.IsLive(door.targetScene)) doors.Add(door);
            _bossDoors = doors.ToArray();
            _bossPortal = BossPortals.Find();
        }

        PromptScene = null;
        if (LockApplies() && !Downed && !penitent.Status.Dead)
        {
            foreach (Door door in _bossDoors)
            {
                if (door == null) continue;
                Vector3 at = door.spawnPoint != null ? door.spawnPoint.position : door.transform.position;
                Vector2 delta = at - penitent.transform.position;
                if (Mathf.Abs(delta.x) <= DoorRangeX && Mathf.Abs(delta.y) <= DoorRangeY)
                {
                    PromptScene = door.targetScene;
                    _promptDoor = door.targetDoor;
                }
            }
            if (BossPortals.IsAt(_bossPortal, penitent.transform.position, out string arena, out string entry))
            {
                PromptScene = arena;
                _promptDoor = entry;
            }
        }

        PromptReady = PromptScene != null && !BossRooms.IsClosed(PromptScene) && EveryoneReady(PromptScene);
        if (PromptReady && IsHost && InteractHeld() && !GameHalted && Time.unscaledTime >= _nextEntry)
            EnterProgress += Time.unscaledDeltaTime / EnterHoldSeconds;
        else
            EnterProgress = 0f;
        if (EnterProgress < 1f) return;

        EnterProgress = 0f;
        _nextEntry = Time.unscaledTime + RefusalRepeatSeconds;
        using MemoryStream stream = new MemoryStream();
        using BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(PromptScene);
        writer.Write(_promptDoor ?? string.Empty);
        Send(LifeOp.BossEntry, stream.ToArray());
        Log($"host starts the fight in {PromptScene}");
    }

    // From the server: everyone goes in, or a latecomer joins a running fight.
    private void ReceiveBossEntry(byte[] data, int start)
    {
        using MemoryStream stream = new MemoryStream(data, start, data.Length - start);
        using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);
        string scene = reader.ReadString();
        string door = reader.ReadString();
        if (!Main.Multiplayer.CurrentlyInLevel || BossRooms.CurrentScene == scene || Downed || Stuck) return;
        _followScene = scene;
        _followTarget = door;
        _followAfter = Mathf.Max(_followAfter, Time.unscaledTime);
        Log($"going into {scene}");
    }

    // Waits out a level load, a pause or a menu, and being down (the new room would stand this player up).
    private void UpdateFollow()
    {
        if (_followScene == null || _following || Downed || Stuck || Time.unscaledTime < _followAfter || GameHalted ||
            Core.Input.HasBlocker("DOOR") || Core.Logic.Penitent.Status.Dead) return;
        _following = true;
        if (BossPortals.IsEntry(_followTarget)) BossPortals.Enter(_followTarget);
        else Core.SpawnManager.SpawnFromDoor(_followScene, _followTarget, true);
    }

    #region Boss cutscene gathering

    // A boss intro starts where one player walks in, and only on that player's copy. The others are
    // moved to the same spot, so their own copy of the trigger starts it at the same moment.
    private const float GatherWaitSeconds = 10f;
    private const float GatherQuietSeconds = 5f;
    private const float GatherStep = 0.5f;

    private string _foughtScene;
    private string _sceneBlocker;
    private float _gatherSentAt = float.NegativeInfinity;
    private string _gatherScene;
    private Vector2 _gatherPoint;
    private float _gatherUntil;

    /// <summary>A scene script took control away (a cutscene) in a boss room whose fight has not begun.</summary>
    internal void OnSceneCutscene(string blocker)
    {
        string scene = BossRooms.CurrentScene;
        PenitentEntity penitent = Core.Logic.Penitent;
        // _foughtScene: the cutscene after the boss dies must not pull anyone.
        if (!RulesApply() || penitent == null || penitent.Status.Dead || Downed || Stuck || !Main.Multiplayer.CurrentlyInLevel ||
            !BossRooms.IsLive(scene) || scene == _foughtScene || BossRooms.IsFightRunning() || Core.Input.HasBlocker("DOOR")) return;
        // A Confessor arena puts everyone on the same spot and never says that its fight has begun, so
        // a cutscene there could be in the middle of it.
        if (BossPortals.ConfessorArena(scene) != 0) return;
        _sceneBlocker = blocker;
        _gatherScene = null;
        if (Time.unscaledTime - _gatherSentAt < GatherQuietSeconds) return;
        _gatherSentAt = Time.unscaledTime;

        // A step further in, so that the others land well inside the trigger.
        float ahead = penitent.Status.Orientation == EntityOrientation.Right ? GatherStep : -GatherStep;
        using MemoryStream stream = new MemoryStream();
        using BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(scene);
        writer.Write(penitent.transform.position.x + ahead);
        writer.Write(penitent.transform.position.y);
        Send(LifeOp.Gather, stream.ToArray());
        Log($"cutscene in {scene} ({blocker}): calling the others to {penitent.transform.position}");
    }

    private void ReceiveGather(string playerName, byte[] data, int start)
    {
        // This copy started its own cutscene just now.
        if (Time.unscaledTime - _gatherSentAt < GatherQuietSeconds) return;
        using MemoryStream stream = new MemoryStream(data, start, data.Length - start);
        using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);
        _gatherScene = reader.ReadString();
        _gatherPoint = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        _gatherUntil = Time.unscaledTime + GatherWaitSeconds;
        Log($"{playerName} started the cutscene in {_gatherScene}");
    }

    // Waits for this copy to finish walking in.
    private void UpdateGather()
    {
        if (_gatherScene == null) return;
        if (Time.unscaledTime > _gatherUntil) { _gatherScene = null; return; }
        PenitentEntity penitent = Core.Logic.Penitent;
        if (!Main.Multiplayer.CurrentlyInLevel || BossRooms.CurrentScene != _gatherScene || penitent == null ||
            GameHalted || Core.Input.HasBlocker("DOOR")) return;
        _gatherScene = null;
        if (Downed || Stuck || penitent.Status.Dead || BossRooms.IsFightRunning() ||
            Core.Input.HasBlocker("CINEMATIC_MODE") || (_sceneBlocker != null && Core.Input.HasBlocker(_sceneBlocker))) return;
        penitent.Teleport(_gatherPoint);
        Log($"moved to the cutscene at {_gatherPoint}");
    }

    #endregion Boss cutscene gathering

    internal void OnBossFightStarted()
    {
        _foughtScene = BossRooms.CurrentScene;
        _bossFight = true;
        SendState();
    }

    // Vanilla takes about ten seconds from the last kill to the way back.
    private const float ArenaLeaveSeconds = 20f;
    private bool _roomWasLive;
    private float _nextRoomCheck;
    private float _arenaDoneAt;

    // Arenas without a BossFightManager say that they are over only by their flag.
    private void UpdateRoomDone()
    {
        if (Time.unscaledTime < _nextRoomCheck) return;
        _nextRoomCheck = Time.unscaledTime + 0.5f;
        string scene = BossRooms.CurrentScene;
        bool live = BossRooms.IsLive(scene);
        if (_roomWasLive && !live) OnBossDefeated();
        _roomWasLive = live;

        // A player who was down at the last kill has an arena script that stopped for good, so
        // nothing takes them back to the Confessor.
        int arena = BossPortals.ConfessorArena(scene);
        if (arena == 0 || live || Downed || Stuck || !LockApplies())
        {
            _arenaDoneAt = 0f;
            return;
        }
        if (_arenaDoneAt == 0f) _arenaDoneAt = Time.unscaledTime;
        if (Time.unscaledTime - _arenaDoneAt < ArenaLeaveSeconds) return;
        _arenaDoneAt = 0f;
        Log($"leaving finished arena {scene}");
        BossPortals.LeaveConfessorArena(arena);
    }

    #endregion Boss room entry

    private void GoDown(PenitentEntity penitent)
    {
        Downed = true;
        _downedTime = Time.time;
        _poseHeld = false;
        _deathState = 0;
        StopRising(penitent);
        _rising.Clear();
        _giveUpArmed = false;
        GiveUpProgress = 0f;
        _incomingUntil = 0f;
        ResetRevive();
        HoldBody(penitent);
        SendState();
    }

    private void HoldBody(PenitentEntity penitent)
    {
        // 1 rather than 0: anything that asks Entity.Dead must still get "alive".
        penitent.Stats.Life.Current = 1f;
        Core.Logic.PlayerCurrentLife = 1f;
        Core.Input.SetBlocker(Blocker, true);
        penitent.Status.Invulnerable = true;
        penitent.Status.Unattacable = true;
        penitent.Status.IsHurt = false;
        SetDamageCollider(penitent, false);
    }

    /// <summary>Undoes the downed state on the body, leaving life as it is.</summary>
    private void StandBody(PenitentEntity penitent)
    {
        Downed = false;
        GiveUpProgress = 0f;
        Core.Input.SetBlocker(Blocker, false);
        if (penitent == null) return;
        penitent.Status.Invulnerable = false;
        penitent.Status.Unattacable = false;
        SetDamageCollider(penitent, true);
        if (penitent.Animator != null)
        {
            penitent.Animator.enabled = true;
            penitent.Animator.ResetTrigger("DEATH");
            penitent.Animator.SetBool("IS_DEAD", false);
        }
    }

    private static void SetDamageCollider(PenitentEntity penitent, bool enabled)
    {
        Collider2D area = penitent.DamageArea == null ? null : penitent.DamageArea.GetComponent<Collider2D>();
        if (area != null) area.enabled = enabled;
    }

    private void GetUp(string why)
    {
        PenitentEntity penitent = Core.Logic.Penitent;
        if (!Downed || penitent == null) return;
        StandBody(penitent);
        float life = Mathf.Max(1f, penitent.Stats.Life.CurrentMax * Mathf.Clamp01(Settings.reviveHealth));
        penitent.Stats.Life.Current = life;
        Core.Logic.PlayerCurrentLife = life;
        if (_rising.Start())
        {
            penitent.Animator.enabled = false;
            Core.Input.SetBlocker(Blocker, true);
        }
        else
        {
            penitent.Animator.Play("Idle");
        }
        penitent.Status.Invulnerable = true;
        _graceUntil = Time.time + ReviveGraceSeconds + (_rising.Active ? DeathAnimationPlayer.RiseSeconds : 0f);
        Log($"got up ({why}), life={life:0}");
        SendState();
    }

    private void BeginSelfResurrection()
    {
        _dropTears = true;
        _keepWorld = true;
        if (ChargesLeft > 0)
        {
            _chargesUsed++;
        }
        else
        {
            Stuck = true;
            _respawnHeld = false;
        }
        // A self-resurrected player counts as alive from now on.
        SendState();
    }

    private void GiveUp()
    {
        PenitentEntity penitent = Core.Logic.Penitent;
        if (!CanGiveUp || penitent == null) return;
        Log($"gave up, charges={ChargesLeft}");
        StandBody(penitent);
        BeginSelfResurrection();
        Kill(penitent);
    }

    private void Kill(PenitentEntity penitent)
    {
        _releasing = true;
        try { penitent.KillInstanteneously(); }
        finally { _releasing = false; }
    }

    // Game over, or nobody left to play with: the held death happens as in vanilla.
    private void ReleaseToVanilla(string why)
    {
        PenitentEntity penitent = Core.Logic.Penitent;
        if (Downed)
        {
            Log($"downed death released ({why})");
            StandBody(penitent);
            if (penitent != null) Kill(penitent);
        }
        else if (Stuck)
        {
            Log($"stuck released ({why})");
            ReleaseStuck();
        }
    }

    private void ReleaseStuck()
    {
        Stuck = false;
        _keepWorld = false;
        if (!_respawnHeld) return;
        _respawnHeld = false;
        if (Core.Logic.Penitent != null) Core.Logic.Penitent.Respawn();
    }

    /// <summary>Called instead of Penitent.Respawn. Returns true to run vanilla's.</summary>
    internal bool OnRespawn(PenitentEntity penitent)
    {
        if (Stuck)
        {
            _respawnHeld = true;
            Log("waiting on the death screen: no self-resurrection charge");
            return false;
        }
        if (!_keepWorld) return true;

        // Self-resurrection: no enemy reset and no flask refill.
        _keepWorld = false;
        float flasks = penitent.Stats.Flask.Current;
        Core.Persistence.RestoreStored();
        penitent.Stats.Flask.Current = flasks;
        Core.Persistence.SaveGame();
        Core.SpawnManager.Respawn();
        return false;
    }

    /// <summary>The guilt fragment of a self-resurrection also takes the Tears of Atonement.</summary>
    internal void OnGuiltDrop()
    {
        if (!_dropTears) return;
        _dropTears = false;
        PenitentEntity penitent = Core.Logic.Penitent;
        // With the penitence that already does this, vanilla handles it.
        if (penitent == null || Core.GuiltManager.DropTearsAlongWithGuilt || !penitent.GuiltDrop ||
            Core.Logic.CurrentLevelConfig.GuiltConfiguration == Tools.Level.Layout.LevelInitializer.GuiltConfigurationEnum.DontGenerateGuilt) return;
        Core.GuiltManager.DroppedTears += penitent.Stats.Purge.Current;
        penitent.Stats.Purge.Current = 0f;
    }

    /// <summary>A Prie Dieu rest, by this player or another.</summary>
    internal void OnWorldRest()
    {
        _chargesUsed = 0;
        if (Stuck)
        {
            Log("released by a Prie Dieu rest");
            ReleaseStuck();
        }
    }

    internal void NoteLocalRest()
    {
        if (!Main.Multiplayer.NetworkManager.IsConnected) return;
        OnWorldRest();
        Send(LifeOp.Rest);
    }

    internal void OnBossDefeated()
    {
        _bossFight = false;
        if (Downed) GetUp("boss defeated");
        SendState();
    }

    #region Updates

    public void Update()
    {
        PenitentEntity penitent = Core.Logic.Penitent;
        if (penitent == null) return;
        UpdateRising(penitent);

        if (_graceUntil > 0f && Time.time >= _graceUntil)
        {
            _graceUntil = 0f;
            if (!Downed) penitent.Status.Invulnerable = false;
        }

        if (!Downed && !penitent.Status.Dead && penitent.Status.IsGrounded)
        {
            _safePosition = penitent.transform.position;
            _hasSafePosition = true;
        }
        UpdateFollow();
        UpdateGather();
        UpdatePrompt(penitent);
        UpdateRoomDone();

        if (Downed) UpdateDowned(penitent);
        else UpdateReviving(penitent);
    }

    private void UpdateDowned(PenitentEntity penitent)
    {
        HoldBody(penitent);
        HoldPose(penitent);

        if (Time.unscaledTime >= _nextBossCheck)
        {
            _nextBossCheck = Time.unscaledTime + 0.5f;
            bool bossFight = IsInBossRoom();
            if (bossFight != _bossFight)
            {
                _bossFight = bossFight;
                SendState();
            }
        }

        // Interact must be released once first, so a button held while dying does not give up.
        bool held = InteractHeld();
        if (!held) _giveUpArmed = true;
        if (held && _giveUpArmed && CanGiveUp && !GameHalted)
            GiveUpProgress += Time.unscaledDeltaTime / Mathf.Max(0.1f, Settings.giveUpSeconds);
        else
            GiveUpProgress = 0f;
        if (GiveUpProgress >= 1f) GiveUp();
    }

    private void HoldPose(PenitentEntity penitent)
    {
        Animator animator = penitent.Animator;
        if (animator == null) return;
        if (_poseHeld)
        {
            // Something switched the animator back on: put the last frame back instead of replaying.
            if (animator.enabled) FreezeDeath(animator);
            return;
        }
        if (!animator.enabled) return;
        if (!penitent.Status.IsGrounded && Time.time - _downedTime < MaxAirSeconds) return;

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        if (state.IsName("Death") || state.IsName("Death Fall"))
        {
            _deathState = state.shortNameHash;
            _rising.Record(penitent.SpriteRenderer.sprite);
            if (state.normalizedTime >= 0.95f) FreezeDeath(animator);
        }
        // The killing hit's own hurt animation can cut the fall off at once: then start it again.
        else if (_deathState != 0 && Time.time - _downedTime > HurtSettleSeconds)
        {
            Log("death animation ended before it could be held");
            FreezeDeath(animator);
        }
        else
        {
            animator.Play("Death");
        }
    }

    private void FreezeDeath(Animator animator)
    {
        animator.enabled = true;
        animator.Play(_deathState, 0, HeldTime);
        animator.Update(0f);
        animator.enabled = false;
        _poseHeld = true;
        // The frozen animator is never read again, so the death is announced here.
        Main.Multiplayer.NetworkManager.SendAnimation(
            (byte)System.Array.FindIndex(Data.AnimationStates.animations, x => x.name == "Death"));
        _rising.Record(Core.Logic.Penitent.SpriteRenderer.sprite);
    }

    // Getting up: the death animation backwards, with input still blocked.
    private void UpdateRising(PenitentEntity penitent)
    {
        if (!_rising.Active) return;
        if (Downed || penitent.Status.Dead) { StopRising(penitent); return; }
        if (_rising.Advance(penitent.SpriteRenderer, penitent.Animator)) return;
        StopRising(penitent);
    }

    private void StopRising(PenitentEntity penitent)
    {
        if (!_rising.Active) return;
        _rising.Stop();
        if (penitent != null && penitent.Animator != null)
        {
            penitent.Animator.enabled = true;
            penitent.Animator.Play("Idle");
        }
        if (!Downed) Core.Input.SetBlocker(Blocker, false);
    }

    private void UpdateReviving(PenitentEntity penitent)
    {
        _reviving = false;
        // Out of reach keeps the progress; getting up, by whatever means, ends it.
        if (_targetName != null && Main.Multiplayer.OtherPlayerManager.FindActivePlayer(_targetName)?.LifeState != PlayerLifeState.Downed)
            ResetRevive();
        OtherPlayerScript body = NearestDownedTeammate(penitent);
        string name = body == null ? null : body.PlayerName;
        if (name != null && name != _targetName)
        {
            ResetRevive();
            _targetName = name;
        }

        bool canRevive = name != null && !penitent.Status.Dead && !penitent.Status.IsHurt &&
            penitent.Status.IsGrounded && !Core.Input.InputBlocked && !GameHalted;
        if (canRevive && InteractHeld())
        {
            _reviving = true;
            _lastAdvance = Time.time;
            _progress += Time.deltaTime / Mathf.Max(0.1f, Settings.reviveSeconds);
        }
        // Interrupted: the progress holds for a while, then drains.
        else if (_progress > 0f && Time.time - _lastAdvance > Settings.reviveHoldSeconds)
        {
            _progress = Mathf.Max(0f, _progress - Settings.reviveDecayPerSecond * Time.deltaTime);
        }

        if (_targetName == null) return;
        if (_progress >= 1f)
        {
            Log($"revived {_targetName}");
            Send(LifeOp.Revive, Encoding.UTF8.GetBytes(_targetName));
            _revivedName = _targetName;
            ResetRevive();
            return;
        }

        int percent = Mathf.FloorToInt(_progress * 100f);
        bool heartbeat = _reviving && Time.unscaledTime >= _nextProgressSend + 1f;
        if ((percent != _sentPercent && Time.unscaledTime >= _nextProgressSend) || heartbeat)
        {
            _sentPercent = percent;
            _nextProgressSend = Time.unscaledTime + ProgressSendInterval;
            List<byte> bytes = new() { (byte)percent };
            bytes.AddRange(Encoding.UTF8.GetBytes(_targetName));
            Send(LifeOp.ReviveProgress, bytes.ToArray());
        }
    }

    private void ResetRevive()
    {
        _targetName = null;
        _progress = 0f;
        _sentPercent = 0;
        _reviving = false;
    }

    private static OtherPlayerScript NearestDownedTeammate(PenitentEntity penitent)
    {
        OtherPlayerScript nearest = null;
        float nearestDistance = ReviveRangeX;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player == null || player.LifeState != PlayerLifeState.Downed) continue;
            Vector2 delta = player.transform.position - penitent.transform.position;
            if (Mathf.Abs(delta.x) > nearestDistance || Mathf.Abs(delta.y) > ReviveRangeY) continue;
            nearestDistance = Mathf.Abs(delta.x);
            nearest = player;
        }
        return nearest;
    }

    // Menus leave time running in co-op, so Interact pressed in one must not count here either.
    private static bool GameHalted => Time.timeScale <= 0f || Core.Logic.IsPaused;

    private static bool InteractHeld() => ReInput.isReady && ReInput.players.GetPlayer(0).GetButton(InteractAction);

    #endregion Updates

    #region Session and network

    public void LevelLoaded(bool inLevel)
    {
        StopRising(Core.Logic.Penitent);
        _poseHeld = false;
        _deathState = 0;
        _revivedName = null;
        // A new scene means a new body: nothing is held over, except that a stuck player who quit
        // to the menu is no longer stuck.
        if (Downed) Log("downed state dropped by a scene change");
        StandBody(Downed ? Core.Logic.Penitent : null);
        ResetRevive();
        Stuck = _respawnHeld = _dropTears = _keepWorld = false;
        // A Confessor arena's fight begins on arrival.
        _bossFight = inLevel && BossPortals.ConfessorArena(BossRooms.CurrentScene) != 0 && BossRooms.IsLive(BossRooms.CurrentScene);
        // Coming back after a game over, the cutscene must gather everyone again.
        if (!BossRooms.IsFightRunning()) _foughtScene = null;
        _roomWasLive = false;
        _arenaDoneAt = 0f;
        _graceUntil = 0f;
        _incomingUntil = 0f;
        _followScene = null;
        _following = _recover = _hasSafePosition = false;
        _followAfter = Time.unscaledTime + FollowDelaySeconds;
        _bossDoors = new Door[0];
        _bossPortal = null;
        _nextDoorScan = Time.unscaledTime + 0.5f;
        PromptScene = null;
        SendState(inLevel);
        if (inLevel && BossRooms.IsFightRunning() && !BossRooms.IsKnown(BossRooms.CurrentScene))
            Log($"boss fight in a scene the boss room table lacks: {BossRooms.CurrentScene}");
    }

    public void Disconnected()
    {
        ReleaseToVanilla("disconnected");
        _chargesUsed = 0;
        _hostName = null;
        _followScene = null;
        PromptScene = null;
        ResetRevive();
    }

    public void SendState() => SendState(Main.Multiplayer.CurrentlyInLevel);

    private void SendState(bool inLevel)
    {
        PlayerLifeState state = !inLevel ? PlayerLifeState.Absent :
            Downed ? PlayerLifeState.Downed :
            Stuck ? PlayerLifeState.Stuck : PlayerLifeState.Alive;
        Send(LifeOp.State, (byte)state, (byte)(_bossFight ? 1 : 0));
    }

    private static void Send(LifeOp op, params byte[] payload) =>
        Main.Multiplayer.NetworkManager.SendPlayerLife(op, payload);

    internal void Receive(string playerName, LifeOp op, byte[] data, int start)
    {
        switch (op)
        {
            case LifeOp.State:
                if (data.Length > start) ReceiveState(playerName, (PlayerLifeState)data[start]);
                break;
            case LifeOp.ReviveProgress:
                if (data.Length <= start) break;
                _reviverName = playerName;
                _incomingProgress = data[start] / 100f;
                _incomingUntil = Time.unscaledTime + 2f;
                break;
            case LifeOp.Revive:
                GetUp("revived by " + playerName);
                break;
            case LifeOp.BossEntry:
                ReceiveBossEntry(data, start);
                break;
            case LifeOp.Host:
                _hostName = playerName;
                break;
            case LifeOp.Gather:
                ReceiveGather(playerName, data, start);
                break;
            case LifeOp.Rest:
                OnWorldRest();
                break;
            case LifeOp.GameOver:
                Log("game over");
                _chargesUsed = 0;
                ReleaseToVanilla("game over");
                break;
        }
    }

    private void ReceiveState(string playerName, PlayerLifeState state)
    {
        PlayerStatus player = Main.Multiplayer.OtherPlayerManager.FindConnectedPlayer(playerName);
        if (player == null || player.LifeState == state) return;
        player.LifeState = state;
        if (state == PlayerLifeState.Downed || state == PlayerLifeState.Stuck)
            Main.Multiplayer.NotificationManager.DisplayNotification(
                $"{playerName} {Main.Multiplayer.LocalizationHandler.Localize(state == PlayerLifeState.Downed ? "down" : "stuck")}");
        OtherPlayerScript body = Main.Multiplayer.CurrentlyInLevel ? Main.Multiplayer.OtherPlayerManager.FindActivePlayer(playerName) : null;
        if (body != null)
        {
            body.RefreshLifeState();
            if (state == PlayerLifeState.Alive && playerName == _revivedName) body.Rise();
        }
        if (state == PlayerLifeState.Alive && playerName == _revivedName) _revivedName = null;
    }

    #endregion Session and network

    private static void Log(string message) =>
        SharedDiagnosticLogger.Info($"[CoopDeath] {message}, localPlayer={Main.Multiplayer.PlayerName}");
}
