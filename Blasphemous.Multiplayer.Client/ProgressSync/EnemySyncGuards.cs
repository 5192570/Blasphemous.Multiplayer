using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Network;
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
/// never executed: the killing hit kills. Offline is unchanged. The exception is a player who turned
/// co-op executions on, for enemies on the shared window (<see cref="EnemyExecutionSync"/>). There the
/// method also deals the opening hit's damage, before any EnemyDamageArea sees the hit, so it is captured here.
/// </summary>
[HarmonyPatch(typeof(Enemy), nameof(Enemy.Execution), typeof(Hit))]
internal static class EnemyNoExecutionOnlinePatch
{
    [HarmonyPrefix]
    private static bool Prefix(Enemy __instance, Hit hit, ref bool __result, out EnemyDamageContext __state)
    {
        __state = null;
        if (!EnemySyncManager.IsConnected || !EnemySyncManager.TryGetHandler(__instance, out EnemySyncHandler handler) ||
            !handler.DisableExecutionOnline) return true;
        EnemyExecutionSync execution = EnemyExecutionSync.Find(__instance);
        if (execution != null && execution.AllowsOpening)
        {
            if (EnemyDeathSyncManager.TryCaptureLocalHit(__instance, hit, out __state)) __state.OpensExecution = true;
            return true;
        }
        __result = false;
        return false;
    }

    [HarmonyPostfix]
    private static void Postfix(EnemyDamageContext __state) => EnemyDeathSyncManager.CompleteLocalHit(__state);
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
        if (!RemotePlayerLineOfSight.IsClear(eye, aim, mask, t, null)) return;

        __result = true;
    }
}

/// <summary>
/// A puppet's PvP hurtbox (its "Sword" child, <see cref="OtherPlayerAttackScript"/>) sits on the
/// Enemy layer, since the local Penitent's attacks hit that layer. Line-of-sight tests that include
/// the Enemy layer then hit the puppet's own box at the end of the line, so a puppet target was never
/// "in sight" there. Vanilla ignores the target's own collider; this ignores every collider of the
/// puppet, so it is treated like the local Penitent (whose colliders are not on the Enemy layer).
/// </summary>
internal static class RemotePlayerLineOfSight
{
    private static readonly RaycastHit2D[] Hits = new RaycastHit2D[16];

    internal static bool IsClear(Vector2 from, Vector2 to, int mask, Transform puppet, Collider2D ignore)
    {
        int count = Physics2D.LinecastNonAlloc(from, to, Hits, mask);
        for (int i = 0; i < count; i++)
        {
            Collider2D collider = Hits[i].collider;
            if (collider == null || collider == ignore) continue;
            if (puppet != null && collider.transform.IsChildOf(puppet)) continue;
            // No puppet blocks sight: a guest standing on the host's Penitent stalled the chase (user).
            if (collider.GetComponentInParent<OtherPlayerScript>() != null) continue;
            return false;
        }
        return true;
    }
}

/// <summary>
/// NodeCanvas CheckLOS2D fails on any collider in its mask other than the agent's and the target's
/// own root collider. The old flagellant gates its chase with it on the Enemy layer (tree node
/// "LOS + IsGrounded → Chase, else Idle"), so with a puppet saved as its target it stood idle mid-
/// range (B22, two players near it: saved=Cracky, Idle for seconds, no chase). For a puppet target
/// the test is repeated ignoring the puppet's own colliders. Runs only when vanilla said no.
/// </summary>
[HarmonyPatch(typeof(CheckLOS2D), "OnCheck")]
internal static class CheckLOS2DRemotePlayerPatch
{
    private static readonly Dictionary<int, float> NextLog = new();
    private static bool _failed;

    // Loaded on first use inside the guarded Apply, so a lookup failure is caught too.
    private static class Refs
    {
        // agentCollider is private in the game's assembly (the reference libraries show it public):
        // reading it directly threw FieldAccessException inside the tree and stopped the AI.
        internal static readonly AccessTools.FieldRef<CheckLOS2D, Collider2D> AgentColliderRef = AccessTools.FieldRefAccess<CheckLOS2D, Collider2D>("agentCollider");
        internal static readonly AccessTools.FieldRef<CheckLOS2D, NodeCanvas.Framework.BBParameter<GameObject>> TargetRef = AccessTools.FieldRefAccess<CheckLOS2D, NodeCanvas.Framework.BBParameter<GameObject>>("LOSTarget");
        internal static readonly AccessTools.FieldRef<CheckLOS2D, NodeCanvas.Framework.BBParameter<LayerMask>> MaskRef = AccessTools.FieldRefAccess<CheckLOS2D, NodeCanvas.Framework.BBParameter<LayerMask>>("layerMask");
    }

    [HarmonyPostfix]
    private static void Postfix(CheckLOS2D __instance, ref bool __result)
    {
        if (__result || _failed || __instance == null || !EnemySyncManager.IsConnected) return;
        // Never let this patch break the tree: on any error, disable it and leave vanilla's answer.
        try { Apply(__instance, ref __result); }
        catch (System.Exception e)
        {
            _failed = true;
            SharedDiagnosticLogger.Info($"[EnemyTargetDiag] CheckLOS2D puppet patch disabled after error: {e.GetType().Name}: {e.Message}");
        }
    }

    private static void Apply(CheckLOS2D __instance, ref bool __result)
    {
        Transform agent = __instance.agent;
        if (agent == null) return;
        GameObject target;
        try { target = Refs.TargetRef(__instance).value; }
        catch (System.NullReferenceException) { return; }
        if (target == null) return;

        if (!RemotePlayerLineOfSight.IsClear(agent.position, target.transform.position, Refs.MaskRef(__instance).value.value, target.transform, Refs.AgentColliderRef(__instance))) return;
        __result = true;

        int id = agent.GetInstanceID();
        if (NextLog.TryGetValue(id, out float next) && Time.time < next) return;
        NextLog[id] = Time.time + 5f;
        SharedDiagnosticLogger.Info($"[EnemyTargetDiag] {agent.name} line of sight to {target.name}: only puppet hurtboxes were in the way, allowed");
    }
}

/// <summary>
/// Some behaviour trees sense players with NodeCanvas CheckTrigger2D (TriggerStay, tag "Penitent")
/// on their visual/hearing sensors and save the touching object as the tree's target. A puppet has
/// no collider, so it never fires the trigger. Handlers register those sensor colliders here; on
/// the scene authority the condition also reports a puppet inside the sensor and saves it as the
/// target. While the player EnemySync committed to (Enemy.Target) is inside any of the enemy's
/// sensors, every sensor saves that player: with players on both sides, the visual and hearing
/// sensors otherwise each saved a different one and the tree turned back and forth (host, B22).
/// When the sensors pick a player the enemy is not committed to, the commitment follows them, so
/// the saved target and Enemy.Target never disagree (that disagreement left it idle).
/// </summary>
internal static class RemoteTriggerSensorBridge
{
    private const float SwitchLogInterval = 1f;

    private static readonly Dictionary<Collider2D, EnemySync> SensorOwners = new Dictionary<Collider2D, EnemySync>();
    private static readonly Dictionary<EnemySync, List<Collider2D>> SensorsByOwner = new Dictionary<EnemySync, List<Collider2D>>();
    private static readonly Dictionary<EnemySync, float> NextSwitchLog = new Dictionary<EnemySync, float>();

    internal static bool HasSensors => SensorOwners.Count > 0;

    internal static void Register(Collider2D sensor, EnemySync owner)
    {
        if (sensor == null || owner == null) return;
        SensorOwners[sensor] = owner;
        if (!SensorsByOwner.TryGetValue(owner, out List<Collider2D> sensors))
        {
            sensors = new List<Collider2D>(2);
            SensorsByOwner[owner] = sensors;
        }
        if (!sensors.Contains(sensor)) sensors.Add(sensor);
    }

    internal static void Unregister(Collider2D sensor)
    {
        if (sensor == null || !SensorOwners.TryGetValue(sensor, out EnemySync owner)) return;
        SensorOwners.Remove(sensor);
        if (owner == null || !SensorsByOwner.TryGetValue(owner, out List<Collider2D> sensors)) return;
        sensors.Remove(sensor);
        if (sensors.Count > 0) return;
        SensorsByOwner.Remove(owner);
        NextSwitchLog.Remove(owner);
    }

    /// <summary>Another player inside this enemy's sensors that it cannot reach, or null.</summary>
    internal static GameObject UnreachableSensedPlayer(EnemySync owner, GameObject except, Collider2D checkedSensor, bool vanillaSawLocal)
    {
        GameObject local = Core.Logic.Penitent == null ? null : Core.Logic.Penitent.gameObject;
        if (local != null && local != except && IsInAnySensor(owner, local, checkedSensor, vanillaSawLocal) && !owner.CanReach(local)) return local;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
        {
            if (player == null || player.gameObject == except || !player.gameObject.activeInHierarchy) continue;
            if (IsInAnySensor(owner, player.gameObject, checkedSensor, vanillaSawLocal) && !owner.CanReach(player.gameObject)) return player.gameObject;
        }
        return null;
    }

    /// <summary>The player (local or puppet) is inside any sensor registered for this enemy.</summary>
    internal static bool IsInAnySensor(EnemySync owner, GameObject player, Collider2D checkedSensor, bool vanillaSawLocal)
    {
        if (player == null || !SensorsByOwner.TryGetValue(owner, out List<Collider2D> sensors)) return false;
        bool local = Core.Logic.Penitent != null && player == Core.Logic.Penitent.gameObject;
        for (int i = 0; i < sensors.Count; i++)
        {
            Collider2D sensor = sensors[i];
            if (sensor == null || !sensor.enabled || !sensor.gameObject.activeInHierarchy) continue;
            if (local && sensor == checkedSensor && vanillaSawLocal) return true;
            // The local Penitent is tested by position like a puppet (its real colliders only answer
            // for the sensor vanilla is checking).
            if (EnemyRemotePerception.IsPuppetInSensor(player, sensor)) return true;
        }
        return false;
    }

    /// <summary>Diagnostic: the saved target moved from one player to another (at most once a second per enemy).</summary>
    internal static void LogTargetSwitch(EnemySync owner, GameObject from, GameObject to, string why)
    {
        if (from == null || to == null || from == to || !IsPlayer(from) || !IsPlayer(to)) return;
        float now = Time.unscaledTime;
        if (NextSwitchLog.TryGetValue(owner, out float next) && now < next) return;
        NextSwitchLog[owner] = now + SwitchLogInterval;
        GameObject committed = owner.Enemy != null ? owner.Enemy.Target : null;
        SharedDiagnosticLogger.Info($"[EnemyTargetDiag] {owner.Enemy?.GetType().Name} sensor target {Describe(from)} -> {Describe(to)} ({why}), committed={Describe(committed)}");
    }

    private static bool IsPlayer(GameObject go) =>
        go.GetComponent<OtherPlayerScript>() != null || (Core.Logic.Penitent != null && go == Core.Logic.Penitent.gameObject);

    private static string Describe(GameObject go)
    {
        if (go == null) return "none";
        if (Core.Logic.Penitent != null && go == Core.Logic.Penitent.gameObject) return "local";
        return go.name;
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
    // The saved target before vanilla's check (it overwrites it on a trigger enter). A saved puppet
    // is destroyed when its player leaves; the blackboard's Transform-to-GameObject converter then
    // throws on every read, which broke the whole tree (B22: NullReferenceException, then "Infinite
    // Loop" every frame). The stale target is replaced by the local Penitent before the tree reads it.
    [HarmonyPrefix]
    private static void Prefix(CheckTrigger2D __instance, out GameObject __state)
    {
        __state = null;
        if (!RemoteTriggerSensorBridge.HasSensors || __instance == null || __instance.saveGameObjectAs == null) return;
        if (!RemoteTriggerSensorBridge.TryGetAuthorityOwner(__instance.agent, out EnemySync owner)) return;
        __state = ReadSaved(__instance, out bool stale);
        if (!stale) return;
        if (Core.Logic.Penitent == null || !TryWriteSaved(__instance, Core.Logic.Penitent.gameObject)) return;
        __state = Core.Logic.Penitent.gameObject;
        SharedDiagnosticLogger.Info($"[EnemyTargetDiag] {owner.Enemy.GetType().Name} sensor {__instance.agent.name}: saved target was destroyed (player left), reset to local");
    }

    internal static GameObject ReadSaved(CheckTrigger2D check, out bool stale)
    {
        stale = false;
        try
        {
            GameObject value = check.saveGameObjectAs.value;
            // Unity's == reports a destroyed object as null while the reference is still set.
            if (!ReferenceEquals(value, null) && value == null) { stale = true; return null; }
            return value;
        }
        catch (System.NullReferenceException)
        {
            stale = true;
            return null;
        }
    }

    internal static bool TryWriteSaved(CheckTrigger2D check, GameObject value)
    {
        try
        {
            check.saveGameObjectAs.value = value;
            return true;
        }
        catch (System.NullReferenceException)
        {
            return false;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(CheckTrigger2D __instance, ref bool __result, GameObject __state)
    {
        if (!RemoteTriggerSensorBridge.HasSensors || __instance == null || __instance.CheckType != TriggerTypes.TriggerStay ||
            !EnemySyncManager.IsConnected) return;
        if (__instance.specifiedTagOnly && __instance.objectTag != "Penitent") return;
        Collider2D sensor = __instance.agent;
        if (!RemoteTriggerSensorBridge.TryGetAuthorityOwner(sensor, out EnemySync owner)) return;
        // Vanilla still senses a downed local body.
        if (Coop.CoopDeathAccess.LocalDowned) __result = false;
        Apply(__instance, ref __result, sensor, owner);
        RemoteTriggerSensorBridge.LogTargetSwitch(owner, __state, ReadSaved(__instance, out _), "sensor " + sensor.name);
    }

    private static void Apply(CheckTrigger2D __instance, ref bool __result, Collider2D sensor, EnemySync owner)
    {
        GameObject committed = owner.Enemy.Target;
        GameObject sensed;
        bool committedIsPlayer = committed != null &&
            (committed.GetComponent<OtherPlayerScript>() != null || (Core.Logic.Penitent != null && committed == Core.Logic.Penitent.gameObject));
        GameObject chosen;
        if (committedIsPlayer && RemoteTriggerSensorBridge.IsInAnySensor(owner, committed, sensor, __result))
        {
            // One target for every sensor while the committed player is sensed by any of them.
            chosen = committed;
            // Reach rule: it faces an unreachable player with the reachable committed one behind it
            // (in its hearing sensor, out of its forward sight). Turn to the committed one (user test).
            if (owner.UsesReachRule && owner.FacesAwayFrom(committed) && owner.CanReach(committed))
            {
                GameObject blocked = RemoteTriggerSensorBridge.UnreachableSensedPlayer(owner, committed, sensor, __result);
                if (blocked != null) owner.TurnToward(committed, blocked);
            }
        }
        else if (committedIsPlayer && owner.KeepsReachableOver(
            sensed = __result && Core.Logic.Penitent != null ? Core.Logic.Penitent.gameObject : RemoteTriggerSensorBridge.FirstPuppetInSensor(sensor), committed))
        {
            // Co-op reach rule: the sensed player is across a ledge, the committed one is reachable
            // nearby (often behind it, outside its sensors). Stay on the committed one and turn to it,
            // so its forward sight and sensors pick them up instead of idling at the ledge.
            owner.TurnToward(committed, sensed);
            if (ReadSaved(__instance, out _) != committed && !TryWriteSaved(__instance, committed)) return;
            __result = true;
            return;
        }
        else if (__result)
        {
            // The local Penitent is in the sensor. Undo a puppet saved earlier by this bridge, which
            // vanilla only overwrites on the next trigger enter.
            GameObject saved = ReadSaved(__instance, out _);
            if (saved != null && saved.GetComponent<OtherPlayerScript>() != null && Core.Logic.Penitent != null)
                TryWriteSaved(__instance, Core.Logic.Penitent.gameObject);
            if (Core.Logic.Penitent != null) owner.CommitSensedTarget(Core.Logic.Penitent.gameObject);
            return;
        }
        else
        {
            chosen = RemoteTriggerSensorBridge.FirstPuppetInSensor(sensor);
        }

        if (chosen == null) return;
        if (ReadSaved(__instance, out _) != chosen && !TryWriteSaved(__instance, chosen)) return;
        // The committed player is in none of the sensors: follow the one they sense. Otherwise the
        // tree chased the saved player while Enemy.Target named the other, and it stood idle
        // (B22, user: saved=Cracky, committed=local; it attacked once the saved one was reset).
        owner.CommitSensedTarget(chosen);
        __result = true;
    }
}
