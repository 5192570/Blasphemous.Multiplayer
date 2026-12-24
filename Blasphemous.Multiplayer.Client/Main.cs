using BepInEx;
using BepInEx.Configuration;
using Rewired;
using UnityEngine;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Ping;

namespace Blasphemous.Multiplayer.Client;

[BepInPlugin(ModInfo.MOD_ID, ModInfo.MOD_NAME, ModInfo.MOD_VERSION)]
[BepInDependency("Blasphemous.ModdingAPI", "3.0.0")]
[BepInDependency("Blasphemous.CheatConsole", "1.1.0")]
internal class Main : BaseUnityPlugin
{
    public static Multiplayer Multiplayer { get; private set; }
    public static Main Instance { get; private set; }

    // BepInEx owns this setting. The mod's own JSON config is not an option here: ModdingAPI loads
    // it from Multiplayer.OnInitialize(), which runs after the plugins are built, so reading the
    // flag there resolves before it exists and Unity is left with the wrong value.
    private ConfigEntry<bool> _runInBackground;
    private ConfigEntry<bool> _acceptInputInBackground;
    private ConfigEntry<bool> _autoConnect;

    /// <summary>
    /// Whether to connect to the last used server once the first save is loaded
    /// </summary>
    internal static bool AutoConnect => Instance != null && Instance._autoConnect != null && Instance._autoConnect.Value;

    private void Start()
    {
        Instance = this;

        // Before anything else: a paused window would never reach the rest of Start().
        ApplyBackgroundExecution();

        Multiplayer = new Multiplayer();

        gameObject.AddComponent<ConnectionDisplay>();
        gameObject.AddComponent<PlayerDisplay>();
        gameObject.AddComponent<FpsDisplay>();
        gameObject.AddComponent<Coop.CoopDeathDisplay>();
    }

    /// <summary>
    /// Unity stops updating and rendering a window that loses focus. A multiplayer client has to
    /// keep its network loop running while the player looks at another window, so background
    /// execution defaults to on and can be turned off in the BepInEx config.
    ///
    /// Only Unity's own property is set. Game or Unity systems are never resumed by hand from the
    /// pause callback, which would leave them in an inconsistent state.
    /// </summary>
    private void ApplyBackgroundExecution()
    {
        ConfigFile pluginConfig = base.Config;

        if (pluginConfig == null)
        {
            // BepInEx builds the config file during the plugin's Awake. If that ever changes, keep
            // the multiplayer behaviour instead of silently falling back to vanilla pausing.
            Application.runInBackground = true;
            SharedDiagnosticLogger.Warn($"[MultiplayerConfig] BepInEx config unavailable, forcing runInBackground={Application.runInBackground}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
            return;
        }

        _runInBackground = pluginConfig.Bind("General", "RunInBackground", true,
            "Keep the game simulating while its window is unfocused. A multiplayer client must keep " +
            "networking while you look at another window; disable for the vanilla pause behaviour.");

        Application.runInBackground = _runInBackground.Value;
        SharedDiagnosticLogger.Info($"[MultiplayerConfig] runInBackground configured={_runInBackground.Value}, applied={Application.runInBackground}, source={pluginConfig.ConfigFilePath}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");

        _acceptInputInBackground = pluginConfig.Bind("General", "AcceptInputInBackground", false,
            "Keep reading controllers while the window is unfocused, so two copies of the game on one PC " +
            "can each be played with their own controller. Keyboard and mouse are switched off while " +
            "unfocused. Needs RunInBackground. Which copy sees which controller is set up outside the mod.");
        SharedDiagnosticLogger.Info($"[MultiplayerConfig] acceptInputInBackground configured={_acceptInputInBackground.Value} (applied once Rewired is ready), localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");

        _autoConnect = pluginConfig.Bind("General", "AutoConnect", false,
            "Connect to the last used server, with the last used name and team, as soon as the first save " +
            "is loaded. Tried once each time the game starts.");
    }

    private const int MaxBackgroundCorrectionsLogged = 10;
    private int _backgroundCorrectionsLogged;

    /// <summary>
    /// The game forces the property back to false after we set it. Both entry points are vanilla
    /// and unconditional, in their Awake:
    ///
    ///   Gameplay.UI.Others.MenuLogic.Landing.Awake()      -> "Run in background was true in landing! Correcting."
    ///   Gameplay.UI.Others.MenuLogic.NewMainMenu.Awake()  -> "Run in background was true! Correcting."
    ///
    /// The second one runs when the main menu level loads, i.e. seconds after our Start(), which is
    /// why the previous test logged applied=True and then every focus loss with runInBackground=False.
    /// Re-asserting is the only option: those writes are not patchable through the property itself,
    /// and a per-frame comparison against the configured value is cheaper than tracking every
    /// vanilla caller.
    /// </summary>
    private void Update()
    {
        RestoreBackgroundExecution("update");
        RestoreBackgroundInput();
        Players.PenitentVisibilityProbe.Tick();
    }

    private void RestoreBackgroundExecution(string source)
    {
        if (_runInBackground == null) return;

        bool requested = _runInBackground.Value;
        if (Application.runInBackground == requested) return;

        bool previous = Application.runInBackground;
        Application.runInBackground = requested;

        if (_backgroundCorrectionsLogged < MaxBackgroundCorrectionsLogged)
        {
            _backgroundCorrectionsLogged++;
            SharedDiagnosticLogger.Info($"[MultiplayerConfig] runInBackground re-applied after external change configured={requested}, was={previous}, source={source}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
        }
        else if (_backgroundCorrectionsLogged == MaxBackgroundCorrectionsLogged)
        {
            _backgroundCorrectionsLogged++;
            SharedDiagnosticLogger.Warn($"[MultiplayerConfig] runInBackground keeps being reset; further corrections are not logged, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
        }
    }

    private const float BackgroundInputCheckInterval = 0.5f;
    private float _nextBackgroundInputCheck;
    private bool _backgroundInputApplied;
    private int _backgroundInputCorrectionsLogged;

    /// <summary>
    /// Rewired drops all input while the window is unfocused (ignoreInputWhenAppNotInFocus, on by
    /// default). With AcceptInputInBackground on, turn it off once Rewired is ready, and put it back
    /// if anything resets it. Checked twice a second, not every frame.
    /// </summary>
    private void RestoreBackgroundInput()
    {
        if (_acceptInputInBackground == null || !_acceptInputInBackground.Value) return;
        if (Time.realtimeSinceStartup < _nextBackgroundInputCheck) return;
        _nextBackgroundInputCheck = Time.realtimeSinceStartup + BackgroundInputCheckInterval;

        try
        {
            if (!ReInput.isReady) return;
            // The focus event is missed when the copy loses focus before Rewired is ready, or starts
            // unfocused. Does nothing when the state already matches.
            HoldKeyboardMouse(Application.isFocused);

            ReInput.ConfigHelper config = ReInput.configuration;
            if (!config.ignoreInputWhenAppNotInFocus) return;

            config.ignoreInputWhenAppNotInFocus = false;
            if (!_backgroundInputApplied)
            {
                _backgroundInputApplied = true;
                SharedDiagnosticLogger.Info($"[MultiplayerConfig] acceptInputInBackground applied: ignoreInputWhenAppNotInFocus={config.ignoreInputWhenAppNotInFocus}, linuxInputSource={config.linuxStandalonePrimaryInputSource}, joysticks={ReInput.controllers.joystickCount}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
            }
            else if (_backgroundInputCorrectionsLogged < MaxBackgroundCorrectionsLogged)
            {
                _backgroundInputCorrectionsLogged++;
                SharedDiagnosticLogger.Info($"[MultiplayerConfig] acceptInputInBackground re-applied after external change, ignoreInputWhenAppNotInFocus={config.ignoreInputWhenAppNotInFocus}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
            }
        }
        catch (System.Exception e)
        {
            _acceptInputInBackground.Value = false;
            SharedDiagnosticLogger.Warn($"[MultiplayerConfig] acceptInputInBackground failed and is off for this run: {e.GetType().Name}: {e.Message}");
        }
    }

    // Keyboard and mouse state before the focus was lost, restored when it comes back.
    private bool _keyboardMouseHeld;
    private bool _keyboardWasEnabled;
    private bool _mouseWasEnabled;
    private bool _keyboardMouseFailureLogged;

    /// <summary>
    /// With background input on, only controllers may reach an unfocused copy: the keyboard and
    /// mouse are switched off on focus loss and restored to their earlier state on focus gain.
    /// </summary>
    private void HoldKeyboardMouse(bool hasFocus)
    {
        if (_acceptInputInBackground == null || !_acceptInputInBackground.Value) return;

        try
        {
            if (!ReInput.isReady) return;
            Controller keyboard = ReInput.controllers.Keyboard;
            Controller mouse = ReInput.controllers.Mouse;

            if (!hasFocus && !_keyboardMouseHeld)
            {
                _keyboardWasEnabled = keyboard != null && keyboard.enabled;
                _mouseWasEnabled = mouse != null && mouse.enabled;
                if (keyboard != null) keyboard.enabled = false;
                if (mouse != null) mouse.enabled = false;
                _keyboardMouseHeld = true;
            }
            else if (hasFocus && _keyboardMouseHeld)
            {
                if (keyboard != null) keyboard.enabled = _keyboardWasEnabled;
                if (mouse != null) mouse.enabled = _mouseWasEnabled;
                _keyboardMouseHeld = false;
            }
            else return;

            SharedDiagnosticLogger.Info($"[MultiplayerConfig] background input: focus={hasFocus}, keyboard={keyboard?.enabled}, mouse={mouse?.enabled}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
        }
        catch (System.Exception e)
        {
            // Retried twice a second, so log the first failure only.
            if (_keyboardMouseFailureLogged) return;
            _keyboardMouseFailureLogged = true;
            SharedDiagnosticLogger.Warn($"[MultiplayerConfig] background input: keyboard/mouse switch failed: {e.GetType().Name}: {e.Message}");
        }
    }

    // These can fire before Start(), so the entry may not exist yet.
    private void OnApplicationFocus(bool hasFocus)
    {
        // Regaining focus is the one moment a client that was paused while the property was false
        // can be put back on the configured value.
        RestoreBackgroundExecution("focus");
        HoldKeyboardMouse(hasFocus);

        SharedDiagnosticLogger.Info($"[MultiplayerConfig] Application focus={hasFocus}, runInBackground={Application.runInBackground}, configured={DescribeRunInBackground()}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
    }

    private void OnApplicationPause(bool paused)
    {
        SharedDiagnosticLogger.Info($"[MultiplayerConfig] Application paused={paused}, runInBackground={Application.runInBackground}, configured={DescribeRunInBackground()}, localPlayer={Multiplayer?.PlayerName}, time={Time.realtimeSinceStartup:0.000}");
    }

    private string DescribeRunInBackground() => _runInBackground != null ? _runInBackground.Value.ToString() : "unbound";
}
