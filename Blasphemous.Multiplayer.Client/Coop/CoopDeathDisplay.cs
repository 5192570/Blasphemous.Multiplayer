using Framework.Managers;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>On-screen lines and bars for the downed, reviving and stuck states.</summary>
internal class CoopDeathDisplay : MonoBehaviour
{
    private const float Width = 520f;
    private const float BarWidth = 260f;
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
                death.IsHost ? Text("bossenter") : $"{Text("bosshost")} {death.HostName}");
            if (death.EnterProgress > 0f) Bar(ref y, death.EnterProgress);
        }
        else if (death.Downed)
        {
            string reviver = death.ReviverName;
            Line(ref y, reviver == null ? Text("youdown") : $"{reviver} {Text("reviving")}");
            if (reviver != null) Bar(ref y, death.IncomingProgress);
            if (death.CanGiveUp)
            {
                Line(ref y, $"{Text("giveup")} ({Text("charges")}: {death.ChargesLeft})");
                if (death.GiveUpProgress > 0f) Bar(ref y, death.GiveUpProgress);
            }
        }
        else if (death.Stuck)
        {
            Line(ref y, Text("youstuck"));
        }
        else if (death.ReviveTargetName != null && (death.Reviving || death.ReviveProgress > 0f || IsNearTarget(death)))
        {
            Line(ref y, $"{Text("revive")} {death.ReviveTargetName}");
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

    private void Line(ref float y, string text)
    {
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
