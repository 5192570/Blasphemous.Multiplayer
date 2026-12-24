using System.Collections.Generic;
using System.Text;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Blasphemous.Multiplayer.Common.Enums;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.BossFight;
using Rewired;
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
    private const int InteractAction = 8;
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

    private bool _releasing;
    private bool _dropTears;
    private bool _keepWorld;
    private bool _respawnHeld;
    private int _chargesUsed;

    private float _downedTime;
    private bool _bossFight;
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
        if (Downed)
        {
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

        _bossFight = IsBossFightRunning();
        if (BodylessKill || (IntentionalKill && !_bossFight))
        {
            Log($"death ({route}), charges={ChargesLeft}");
            BeginSelfResurrection();
            return true;
        }

        GoDown(penitent);
        Log($"downed ({route}), bossFight={_bossFight}, grounded={penitent.Status.IsGrounded}");
        return false;
    }

    private void GoDown(PenitentEntity penitent)
    {
        Downed = true;
        _downedTime = Time.time;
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
        penitent.Animator.Play("Idle");
        penitent.Status.Invulnerable = true;
        _graceUntil = Time.time + ReviveGraceSeconds;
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
    }

    #region Updates

    public void Update()
    {
        PenitentEntity penitent = Core.Logic.Penitent;
        if (penitent == null) return;

        if (_graceUntil > 0f && Time.time >= _graceUntil)
        {
            _graceUntil = 0f;
            if (!Downed) penitent.Status.Invulnerable = false;
        }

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
            bool bossFight = IsBossFightRunning();
            if (bossFight != _bossFight)
            {
                _bossFight = bossFight;
                SendState();
            }
        }

        // Interact must be released once first, so a button held while dying does not give up.
        bool held = InteractHeld();
        if (!held) _giveUpArmed = true;
        if (held && _giveUpArmed && CanGiveUp && Time.timeScale > 0f)
            GiveUpProgress += Time.unscaledDeltaTime / Mathf.Max(0.1f, Settings.giveUpHoldSeconds);
        else
            GiveUpProgress = 0f;
        if (GiveUpProgress >= 1f) GiveUp();
    }

    private void HoldPose(PenitentEntity penitent)
    {
        Animator animator = penitent.Animator;
        if (animator == null || !animator.enabled) return;
        if (!penitent.Status.IsGrounded && Time.time - _downedTime < MaxAirSeconds) return;

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        if (!state.IsName("Death") && !state.IsName("Death Fall"))
            animator.Play("Death");
        else if (state.normalizedTime >= 0.95f)
            animator.enabled = false;
    }

    private void UpdateReviving(PenitentEntity penitent)
    {
        _reviving = false;
        OtherPlayerScript body = NearestDownedTeammate(penitent);
        string name = body == null ? null : body.PlayerName;
        if (name != null && name != _targetName)
        {
            ResetRevive();
            _targetName = name;
        }

        bool canRevive = name != null && !penitent.Status.Dead && !penitent.Status.IsHurt &&
            penitent.Status.IsGrounded && !Core.Input.InputBlocked && Time.timeScale > 0f;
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

    private static bool InteractHeld() => ReInput.isReady && ReInput.players.GetPlayer(0).GetButton(InteractAction);

    private static bool IsBossFightRunning()
    {
        foreach (BossFightManager fight in Object.FindObjectsOfType<BossFightManager>())
            if (fight.IsFightStarted) return true;
        return false;
    }

    #endregion Updates

    #region Session and network

    public void LevelLoaded(bool inLevel)
    {
        // A new scene means a new body: nothing is held over, except that a stuck player who quit
        // to the menu is no longer stuck.
        if (Downed) Log("downed state dropped by a scene change");
        StandBody(Downed ? Core.Logic.Penitent : null);
        ResetRevive();
        Stuck = _respawnHeld = _dropTears = _keepWorld = false;
        _bossFight = false;
        _graceUntil = 0f;
        _incomingUntil = 0f;
        SendState(inLevel);
    }

    public void Disconnected()
    {
        ReleaseToVanilla("disconnected");
        _chargesUsed = 0;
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
        if (body != null) body.RefreshLifeState();
    }

    #endregion Session and network

    private static void Log(string message) =>
        SharedDiagnosticLogger.Info($"[CoopDeath] {message}, localPlayer={Main.Multiplayer.PlayerName}");
}
