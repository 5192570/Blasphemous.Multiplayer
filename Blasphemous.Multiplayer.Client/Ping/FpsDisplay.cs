using Blasphemous.ModdingAPI.Helpers;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Ping;

/// <summary>
/// Small frame-rate readout while connected, above the player list. Frames are counted over half a
/// second and the text is rebuilt only then, so it costs almost nothing per frame.
/// </summary>
public class FpsDisplay : MonoBehaviour
{
    private const float SampleWindow = 0.5f;
    private const int WIDTH = 160;
    private const int HEIGHT = 25;

    private int _frames;
    private float _windowStart;
    private string _text = string.Empty;
    private GUIStyle _style;

    private void Update()
    {
        _frames++;
        float now = Time.unscaledTime;
        float elapsed = now - _windowStart;
        if (elapsed < SampleWindow) return;

        float fps = _frames / elapsed;
        _text = $"{fps:0} FPS ({1000f / fps:0.0} ms)";
        _frames = 0;
        _windowStart = now;
    }

    private void OnGUI()
    {
        if (!SceneHelper.GameSceneLoaded || !Main.Multiplayer.NetworkManager.IsConnected)
            return;

        _style ??= new GUIStyle(GUI.skin.box)
        {
            alignment = TextAnchor.MiddleCenter,
        };
        GUI.Label(new Rect(Screen.width - WIDTH - 10, 165, WIDTH, HEIGHT), _text, _style);
    }
}
