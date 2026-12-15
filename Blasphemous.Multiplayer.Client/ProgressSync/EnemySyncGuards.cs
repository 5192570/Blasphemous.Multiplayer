using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.Framework.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using NodeCanvas.Tasks.Conditions;
using ParadoxNotion;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Online, enemies whose handler sets <see cref="EnemySyncHandler.DisableExecutionOnline"/> are
/// never executed: the killing hit kills. Offline is unchanged.
/// </summary>
[HarmonyPatch(typeof(Enemy), nameof(Enemy.Execution), typeof(Hit))]
internal static class EnemyNoExecutionOnlinePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Enemy __instance, ref bool __result)
    {
        if (!EnemySyncManager.IsConnected || !EnemySyncManager.TryGetHandler(__instance, out EnemySyncHandler handler) ||
            !handler.DisableExecutionOnline) return true;
        __result = false;
        return false;
    }
}

/// <summary>
/// Keeps a follower's behaviour tree stopped when vanilla code restarts it outside the AI
/// (the Acolyte restarts it from Damage after a parry and from EnablePhysics). Only handlers
/// that set <see cref="EnemySyncHandler.BlockFollowerBehaviourStart"/> are affected, and only
/// once authority is decided, so the first authority start is never lost.
/// </summary>
[HarmonyPatch(typeof(EnemyBehaviour), nameof(EnemyBehaviour.StartBehaviour))]
internal static class EnemyFollowerBehaviourStartGuard
{
    [HarmonyPrefix]
    private static bool Prefix(EnemyBehaviour __instance)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return true;
        Enemy enemy = __instance.GetComponentInParent<Enemy>();
        if (!EnemySyncManager.TryGetHandler(enemy, out EnemySyncHandler handler) || !handler.BlockFollowerBehaviourStart) return true;
        EnemySync sync = enemy.GetComponent<EnemySync>();
        return sync == null || !sync.IsFollower;
    }
}

/// <summary>
/// Remote players: VisionCone only accepts a line of sight that hits the target's layer, which a
/// puppet (no collider) never has. For a puppet target, repeat the vanilla distance, facing and
/// angle test and accept a line clear of the sight mask's other layers.
/// </summary>
[HarmonyPatch(typeof(VisionCone), nameof(VisionCone.CanSeeTarget))]
internal static class VisionConeRemotePlayerPatch
{
    [HarmonyPostfix]
    private static void Postfix(VisionCone __instance, Transform t, string targetLayer, ref bool __result)
    {
        if (__result || t == null || __instance == null || targetLayer != "Penitent" || !EnemySyncManager.IsConnected) return;
        if (t.GetComponent<OtherPlayerScript>() == null) return;

        Vector2 eye = (Vector2)__instance.transform.position + __instance.sightOffset;
        Vector2 aim = t.position + Vector3.up * __instance.targetHeightOffset;
        if (Vector2.Distance(eye, t.position) > __instance.sightDistance) return;

        Vector2 delta = aim - eye;
        if (__instance.cantSeeBackwards && __instance.EntityOwner != null)
        {
            int facing = __instance.EntityOwner.Status.Orientation == EntityOrientation.Right ? 1 : -1;
            if ((facing == 1 && delta.x < 0f) || (facing == -1 && delta.x > 0f)) return;
        }
        float angle = Mathf.Atan2(Mathf.Abs(delta.y), Mathf.Abs(delta.x)) * Mathf.Rad2Deg;
        if (angle > __instance.visionAngle) return;

        int penitentLayer = LayerMask.NameToLayer("Penitent");
        int mask = __instance.sightCollisionMask.value;
        if (penitentLayer >= 0) mask &= ~(1 << penitentLayer);
        if (Physics2D.Linecast(eye, aim, mask).collider != null) return;

        __result = true;
    }
}

/// <summary>
/// Some behaviour trees sense players with NodeCanvas CheckTrigger2D (TriggerStay, tag "Penitent")
/// on their visual/hearing sensors and save the touching object as the tree's target. A puppet has
/// no collider, so it never fires the trigger. Handlers register those sensor colliders here; on
/// the scene authority the condition also reports a puppet inside the sensor and saves it as the
/// target, preferring the player EnemySync committed to (Enemy.Target).
/// </summary>
internal static class RemoteTriggerSensorBridge
{
    private static readonly Dictionary<Collider2D, EnemySync> SensorOwners = new Dictionary<Collider2D, EnemySync>();

    internal static bool HasSensors => SensorOwners.Count > 0;

    internal static void Register(Collider2D sensor, EnemySync owner)
    {
        if (sensor != null && owner != null) SensorOwners[sensor] = owner;
    }

    internal static void Unregister(Collider2D sensor)
    {
        if (sensor != null) SensorOwners.Remove(sensor);
    }

    internal static bool TryGetAuthorityOwner(Collider2D sensor, out EnemySync owner)
    {
        owner = null;
        if (sensor == null || !SensorOwners.TryGetValue(sensor, out owner) || owner == null) return false;
        return owner.IsAuthority && owner.Enemy != null;
    }

    internal static GameObject FirstPuppetInSensor(Collider2D sensor)
    {
        if (Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null) return null;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player == null || !player.gameObject.activeInHierarchy) continue;
            if (EnemyRemotePerception.IsPuppetInSensor(player.gameObject, sensor)) return player.gameObject;
        }
        return null;
    }
}

[HarmonyPatch(typeof(CheckTrigger2D), "OnCheck")]
internal static class CheckTrigger2DRemotePlayerPatch
{
    [HarmonyPostfix]
    private static void Postfix(CheckTrigger2D __instance, ref bool __result)
    {
        if (!RemoteTriggerSensorBridge.HasSensors || __instance == null || __instance.CheckType != TriggerTypes.TriggerStay ||
            !EnemySyncManager.IsConnected) return;
        if (__instance.specifiedTagOnly && __instance.objectTag != "Penitent") return;
        Collider2D sensor = __instance.agent;
        if (!RemoteTriggerSensorBridge.TryGetAuthorityOwner(sensor, out EnemySync owner)) return;

        GameObject committed = owner.Enemy.Target;
        bool committedIsPuppet = committed != null && committed.GetComponent<OtherPlayerScript>() != null;
        GameObject chosen;
        if (committedIsPuppet && EnemyRemotePerception.IsPuppetInSensor(committed, sensor))
        {
            chosen = committed;
        }
        else if (__result)
        {
            // The local Penitent is in the sensor. Undo a puppet saved earlier by this bridge, which
            // vanilla only overwrites on the next trigger enter.
            GameObject saved = __instance.saveGameObjectAs.value;
            if (saved != null && saved.GetComponent<OtherPlayerScript>() != null && Core.Logic.Penitent != null)
                __instance.saveGameObjectAs.value = Core.Logic.Penitent.gameObject;
            return;
        }
        else
        {
            chosen = RemoteTriggerSensorBridge.FirstPuppetInSensor(sensor);
        }

        if (chosen == null) return;
        if (__instance.saveGameObjectAs.value != chosen) __instance.saveGameObjectAs.value = chosen;
        __result = true;
    }
}
