using Framework.Managers;
using Rewired;
using Tools.UI;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>On-screen lines and bars for the downed, reviving and stuck states.</summary>
internal class CoopDeathDisplay : MonoBehaviour
{
    private const float Width = 520f;
    private const float BarWidth = 260f;
    private const float GlyphSize = 30f;
    private GUIStyle _style;

    private void OnGUI()
    {
        CoopDeathManager death = CoopDeathAccess.Manager;
        if (death == null || !Main.Multiplayer.CurrentlyInLevel || Core.Logic.Penitent == null) return;

        _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20 };

        float y = Screen.height * 0.68f;
        if (death.PromptDoor != null)
        {
            Line(ref y, BossRooms.IsClosed(death.PromptDoor.targetScene) ? Text("bossclosed") :
                !death.PromptReady ? Text("bosswait") :
                death.IsHost ? Text("bossenter") : $"{Text("bosshost")} {death.HostName}",
                death.PromptReady && death.IsHost);
            if (death.EnterProgress > 0f) Bar(ref y, death.EnterProgress);
        }
        else if (death.Downed)
        {
            string reviver = death.ReviverName;
            Line(ref y, reviver == null ? Text("youdown") : $"{reviver} {Text("reviving")}");
            if (reviver != null) Bar(ref y, death.IncomingProgress);
            if (death.CanGiveUp)
            {
                Line(ref y, $"{Text("giveup")} ({Text("charges")}: {death.ChargesLeft})", true);
                if (death.GiveUpProgress > 0f) Bar(ref y, death.GiveUpProgress);
            }
        }
        else if (death.Stuck)
        {
            Line(ref y, Text("youstuck"));
        }
        else if (death.ReviveTargetName != null && (death.Reviving || death.ReviveProgress > 0f || IsNearTarget(death)))
        {
            Line(ref y, $"{Text("revive")} {death.ReviveTargetName}", true);
            Bar(ref y, death.ReviveProgress);
        }
    }

    private static bool IsNearTarget(CoopDeathManager death)
    {
        var body = Main.Multiplayer.OtherPlayerManager.FindActivePlayer(death.ReviveTargetName, false);
        return body != null && body.LifeState == Common.Enums.PlayerLifeState.Downed &&
            Vector2.Distance(body.transform.position, Core.Logic.Penitent.transform.position) < 2.5f;
    }

    private static string Text(string key) => Main.Multiplayer.LocalizationHandler.Localize(key);

    // The game's own glyph for Interact, for whichever controller is in use.
    private void DrawInteractGlyph(float right, float centreY)
    {
        if (!ReInput.isReady) return;
        InputAction action = ReInput.mapping.GetAction(CoopDeathManager.InteractAction);
        if (action == null) return;
        ActionElementMap map = Core.ControlRemapManager.FindLastElementMapByInputAction(action, AxisRange.Positive, Core.Input.ActiveController);
        if (map == null) return;
        ButtonDescription button = InputIcon.GetButtonDescriptionByButtonKey(map.elementIdentifierName);

        float width = GlyphSize;
        if (button.icon != null)
        {
            Rect source = button.icon.textureRect;
            width = GlyphSize * source.width / source.height;
        }
        float labelWidth = string.IsNullOrEmpty(button.text) ? 0f : _style.CalcSize(new GUIContent(button.text)).x;
        width = Mathf.Max(width, labelWidth + 8f);
        Rect rect = new Rect(right - width, centreY - GlyphSize / 2f, width, GlyphSize);

        GUI.color = Color.white;
        if (button.icon != null)
        {
            Texture2D texture = button.icon.texture;
            Rect source = button.icon.textureRect;
            GUI.DrawTextureWithTexCoords(rect, texture, new Rect(source.x / texture.width, source.y / texture.height,
                source.width / texture.width, source.height / texture.height));
        }
        if (labelWidth > 0f) GUI.Label(rect, button.text, _style);
    }

    private void Line(ref float y, string text, bool interact = false)
    {
        if (interact)
            DrawInteractGlyph((Screen.width - _style.CalcSize(new GUIContent(text)).x) / 2f - 8f, y + 14f);
        Rect rect = new Rect((Screen.width - Width) / 2f, y, Width, 28f);
        GUI.color = Color.black;
        GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), text, _style);
        GUI.color = Color.white;
        GUI.Label(rect, text, _style);
        y += 30f;
    }

    private static void Bar(ref float y, float progress)
    {
        Rect back = new Rect((Screen.width - BarWidth) / 2f, y, BarWidth, 10f);
        GUI.color = new Color(0f, 0f, 0f, 0.7f);
        GUI.DrawTexture(back, Texture2D.whiteTexture);
        GUI.color = new Color(0.671f, 0.604f, 0.247f);
        GUI.DrawTexture(new Rect(back.x, back.y, BarWidth * Mathf.Clamp01(progress), back.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
        y += 18f;
    }
}
