using System.Collections.Generic;
using Blasphemous.ModdingAPI;
using Gameplay.GameControllers.Enemies.Menina;
using Gameplay.GameControllers.Enemies.Menina.AI;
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

    private static string Describe(MeninaBehaviour behaviour)
    {
        Menina menina = behaviour.Menina != null ? behaviour.Menina : behaviour.GetComponent<Menina>();
        string state = "none";
        if (menina != null && menina.StateMachine != null && menina.StateMachine.GetCurrentState != null)
            state = menina.StateMachine.GetCurrentState.GetType().Name;

        string hearing = "null";
        try
        {
            Collider2D sensor = behaviour.GetHearingSensor();
            if (sensor != null) hearing = $"{sensor.name}(enabled={sensor.enabled}, active={sensor.gameObject.activeInHierarchy})";
        }
        catch (System.Exception) { hearing = "missing"; }

        string target = menina != null && menina.Target != null ? menina.Target.name : "null";
        return $"name={behaviour.gameObject.name}, behaviourEnabled={behaviour.enabled}, enableOnLoad={behaviour.EnableBehaviourOnLoad}, " +
               $"state={state}, isAwake={behaviour.IsAwake}, heard={behaviour.PlayerHeard}, seen={behaviour.PlayerSeen}, hearing={hearing}, " +
               $"target={target}, distance={(menina != null ? menina.DistanceToTarget : -1f):0.0}, activationRange={(menina != null ? menina.ActivationRange : -1f):0.0}, " +
               $"controller={(menina != null && menina.Controller != null && menina.Controller.enabled)}, dead={(menina != null && menina.Status.Dead)}";
    }
}
