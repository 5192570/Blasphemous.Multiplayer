using Blasphemous.ModdingAPI;
using Framework.Managers;
using HarmonyLib;
using System.Reflection;
using Tools.Level.Actionables;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Shares decor <see cref="BreakableObject"/> breaks (signs, hanged corpses, urns...) with every
/// connected player.
///
/// The game keys a breakable by its object name plus the level name (BreakableObject.GetHashId)
/// and keeps broken ones in Core.Logic.BreakableManager until a Prie Dieu or a respawn resets
/// them, so the state is session-only and never stored as progress.
/// - Same scene: the receiver runs the native Damage(), so the break animation, sound, collider
///   shutdown, OnBreak listeners and the BreakableManager entry all happen as vanilla. Only the
///   breaker's equipment effects (InventoryManager.OnBreakBreakable) are skipped.
/// - Another scene: only the BreakableManager entry is added. Vanilla applies that list on a load
///   only in scenes with a persistence snapshot (visited before; LoadSnapShot skips objects with no
///   data), so <see cref="ApplyKnownBreaksOnLoad"/> does it once per load for the rest, in the
///   broken pose and without the break's effects.
/// </summary>
public static class BreakableSyncManager
{
    private static readonly FieldInfo DestroyedField = AccessTools.Field(typeof(BreakableObject), "destroyed");
    private static readonly FieldInfo SpriteRendererField = AccessTools.Field(typeof(BreakableObject), "spriteRenderer");
    private static readonly MethodInfo SoftDisableMethod = AccessTools.Method(typeof(BreakableObject), "SoftDisable");
    private static readonly MethodInfo HardDisableMethod = AccessTools.Method(typeof(BreakableObject), "HardDisable");

    private static bool _applyingRemoteBreak;

    internal static bool IsApplyingRemoteBreak => _applyingRemoteBreak;

    internal static bool IsDestroyed(BreakableObject breakable) =>
        DestroyedField != null && (bool)DestroyedField.GetValue(breakable);

    internal static void ReportLocalBreak(BreakableObject breakable)
    {
        if (_applyingRemoteBreak || breakable == null || Main.Multiplayer == null || Main.Multiplayer.NetworkManager == null ||
            !Main.Multiplayer.NetworkManager.IsConnected || Core.LevelManager.currentLevel == null)
            return;

        string sceneName = Core.LevelManager.currentLevel.LevelName;
        SpriteRenderer renderer = SpriteRendererField == null ? null : SpriteRendererField.GetValue(breakable) as SpriteRenderer;
        Vector3 position = breakable.transform.position;
        Main.Multiplayer.NetworkManager.SendBreakableBroken(sceneName, breakable.gameObject.name,
            new Vector2(position.x, position.y), renderer != null && renderer.flipX);
        ModLog.Info($"[BreakableSync] Sent break of {breakable.gameObject.name} in {sceneName}");
    }

    // BreakableObject.GetHashId, computable without the object.
    private static int HashId(string objectName, string sceneName) => Animator.StringToHash(objectName + sceneName);

    public static void ApplyRemoteBreak(string sourcePlayerName, string sceneName, string objectName, Vector2 position, bool flipX)
    {
        if (Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName)
        {
            // Not loaded here: remember it, as the breaker's own game does, for when this player enters.
            Core.Logic.BreakableManager.AddBreakable(HashId(objectName, sceneName));
            ModLog.Info($"[BreakableSync] Recorded break of {objectName} in {sceneName} from {sourcePlayerName} (not loaded here)");
            return;
        }

        // Rare event: a scene search here is cheaper than keeping a registry alive every frame.
        // Names are not guaranteed unique, so the nearest same-named object wins.
        BreakableObject target = null;
        float best = float.MaxValue;
        foreach (BreakableObject candidate in Object.FindObjectsOfType<BreakableObject>())
        {
            if (candidate == null || candidate.gameObject.name != objectName)
                continue;
            Vector3 p = candidate.transform.position;
            float distance = (new Vector2(p.x, p.y) - position).sqrMagnitude;
            if (distance < best)
            {
                best = distance;
                target = candidate;
            }
        }

        if (target == null)
        {
            Core.Logic.BreakableManager.AddBreakable(HashId(objectName, sceneName));
            ModLog.Warn($"[BreakableSync] {sourcePlayerName} broke {objectName} in {sceneName}, but no such breakable exists here");
            return;
        }
        if (IsDestroyed(target))
            return;

        _applyingRemoteBreak = true;
        try
        {
            target.Damage();
            SpriteRenderer renderer = SpriteRendererField == null ? null : SpriteRendererField.GetValue(target) as SpriteRenderer;
            if (renderer != null)
                renderer.flipX = flipX;
        }
        finally
        {
            _applyingRemoteBreak = false;
        }
        ModLog.Info($"[BreakableSync] Applied break of {objectName} from {sourcePlayerName}");
    }

    /// <summary>
    /// Once per scene load while connected: breakables that another player broke while this player
    /// was elsewhere are in the BreakableManager list but still intact here. Put them in the broken
    /// pose as vanilla's load does (SetCurrentPersistentState), with no break animation, sound or
    /// OnBreak, since the break happened earlier.
    /// </summary>
    internal static void ApplyKnownBreaksOnLoad()
    {
        if (Core.LevelManager.currentLevel == null || Core.Logic == null || Core.Logic.BreakableManager == null) return;
        string sceneName = Core.LevelManager.currentLevel.LevelName;
        int applied = 0;
        foreach (BreakableObject breakable in Object.FindObjectsOfType<BreakableObject>())
        {
            if (breakable == null || IsDestroyed(breakable) ||
                !Core.Logic.BreakableManager.ContainsBreakable(HashId(breakable.gameObject.name, sceneName)))
                continue;
            if (DestroyedField != null) DestroyedField.SetValue(breakable, true);
            MethodInfo disable = breakable.SoftDisableWhenBroken ? SoftDisableMethod : HardDisableMethod;
            if (disable != null) disable.Invoke(breakable, null);
            applied++;
        }
        if (applied > 0) ModLog.Info($"[BreakableSync] Applied {applied} break(s) made by other players while away, in {sceneName}");
    }
}

[HarmonyPatch(typeof(BreakableObject), nameof(BreakableObject.Damage))]
internal static class BreakableObjectDamageSync_Patch
{
    public static void Prefix(BreakableObject __instance, out bool __state)
    {
        __state = BreakableSyncManager.IsDestroyed(__instance);
    }

    public static void Postfix(BreakableObject __instance, bool __state)
    {
        // Only a real intact -> broken transition is shared; repeated hits on rubble are not.
        if (!__state && BreakableSyncManager.IsDestroyed(__instance))
            BreakableSyncManager.ReportLocalBreak(__instance);
    }
}

[HarmonyPatch(typeof(InventoryManager), nameof(InventoryManager.OnBreakBreakable))]
internal static class BreakableRemoteInventoryEffect_Patch
{
    // Bead/prayer "on break" bonuses belong to the player who broke the object.
    public static bool Prefix() => !BreakableSyncManager.IsApplyingRemoteBreak;
}
