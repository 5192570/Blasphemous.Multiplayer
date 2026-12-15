using System.Collections.Generic;
using Blasphemous.ModdingAPI;
using Gameplay.GameControllers.Enemies.Menina;
using Gameplay.GameControllers.Enemies.Menina.AI;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Temporary read-only probe for "a spawned Menina does nothing" (user, offline). Vanilla wakes it
/// only through PlayerHeard (hearing sensor TriggerStay) → MeninaStateChase, and moves it only while
/// Menina.OnUpdate keeps the controller on (within ActivationRange). Logs that chain once per second
/// per Menina: an OnStart line, then the wake inputs from MeninaBehaviour.OnUpdate. No OnUpdate lines
/// at all means EnemyBehaviour.Update never reached it (EnableBehaviourOnLoad false). Changes nothing.
/// Remove once the Menina question is settled (EnemyDiagnostics.EnableMeninaProbe).
/// </summary>
[HarmonyPatch]
internal static class MeninaProbe
{
    private static readonly Dictionary<int, float> NextLog = new Dictionary<int, float>();

    [HarmonyPatch(typeof(MeninaBehaviour), nameof(MeninaBehaviour.OnStart))]
    [HarmonyPostfix]
    private static void OnStartPostfix(MeninaBehaviour __instance)
    {
        if (!EnemyDiagnostics.EnableMeninaProbe || __instance == null) return;
        ModLog.Info($"[MeninaProbe] OnStart {Describe(__instance)}");
    }

    [HarmonyPatch(typeof(MeninaBehaviour), nameof(MeninaBehaviour.OnUpdate))]
    [HarmonyPostfix]
    private static void OnUpdatePostfix(MeninaBehaviour __instance)
    {
        if (!EnemyDiagnostics.EnableMeninaProbe || __instance == null) return;
        int id = __instance.GetInstanceID();
        if (NextLog.TryGetValue(id, out float next) && Time.realtimeSinceStartup < next) return;
        NextLog[id] = Time.realtimeSinceStartup + 1f;
        ModLog.Info($"[MeninaProbe] Update {Describe(__instance)}");
    }

    // geom = the player's body point lies inside the collider (pure geometry); touching = physics
    // reports a contact with the sensor's detection layers. geom true + touching false means the
    // physics contact itself is missing, not the sensor placement.
    private static string DescribeSensor(Collider2D sensor)
    {
        if (sensor == null) return "null";
        CollisionSensor collisionSensor = sensor.GetComponent<CollisionSensor>();
        int mask = collisionSensor != null ? collisionSensor.sensorLayerDetection.value : 0;
        bool geom = false;
        var penitent = Framework.Managers.Core.Logic.Penitent;
        if (penitent != null)
        {
            Vector3 p = penitent.transform.position;
            geom = sensor.OverlapPoint(p + Vector3.up * 0.5f) || sensor.OverlapPoint(p + Vector3.up);
        }
        Bounds b = sensor.bounds;
        return $"{sensor.name}(enabled={sensor.enabled}, trigger={sensor.isTrigger}, layer={LayerMask.LayerToName(sensor.gameObject.layer)}, " +
               $"mask={mask}, geom={geom}, touching={(mask != 0 && sensor.IsTouchingLayers(mask))}, bounds={b.min}..{b.max})";
    }

    private static string Describe(MeninaBehaviour behaviour)
    {
        Menina menina = behaviour.Menina != null ? behaviour.Menina : behaviour.GetComponent<Menina>();
        string state = "none";
        if (menina != null && menina.StateMachine != null && menina.StateMachine.GetCurrentState != null)
            state = menina.StateMachine.GetCurrentState.GetType().Name;

        string hearing = "null";
        try { hearing = DescribeSensor(behaviour.GetHearingSensor()); } catch (System.Exception) { hearing = "missing"; }
        string vision = "null";
        try { vision = DescribeSensor(behaviour.GetVisualSensor()); } catch (System.Exception) { vision = "missing"; }

        Rigidbody2D body = menina != null ? menina.GetComponent<Rigidbody2D>() : null;
        string rb = body == null ? "none" : $"{body.bodyType}/simulated={body.simulated}/awake={body.IsAwake()}/fullKinematic={body.useFullKinematicContacts}";
        string rootPos = menina != null ? menina.transform.position.ToString() : "?";
        string playerPos = Framework.Managers.Core.Logic.Penitent != null ? Framework.Managers.Core.Logic.Penitent.transform.position.ToString() : "?";

        string target = menina != null && menina.Target != null ? menina.Target.name : "null";
        return $"name={behaviour.gameObject.name}, behaviourEnabled={behaviour.enabled}, enableOnLoad={behaviour.EnableBehaviourOnLoad}, " +
               $"state={state}, isAwake={behaviour.IsAwake}, heard={behaviour.PlayerHeard}, seen={behaviour.PlayerSeen}, hearing={hearing}, vision={vision}, " +
               $"rootLayer={(menina != null ? LayerMask.LayerToName(menina.gameObject.layer) : "?")}, rb={rb}, root={rootPos}, player={playerPos}, facing={(menina != null ? menina.Status.Orientation.ToString() : "?")}, " +
               $"target={target}, distance={(menina != null ? menina.DistanceToTarget : -1f):0.0}, activationRange={(menina != null ? menina.ActivationRange : -1f):0.0}, " +
               $"controller={(menina != null && menina.Controller != null && menina.Controller.enabled)}, dead={(menina != null && menina.Status.Dead)}, " +
               $"penitentLayer={LayerMask.NameToLayer("Penitent")}, ignoreDefaultVsPenitent={(LayerMask.NameToLayer("Penitent") >= 0 && Physics2D.GetIgnoreLayerCollision(0, LayerMask.NameToLayer("Penitent")))}";
    }
}
