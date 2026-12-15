using System.Collections.Generic;
using System.Reflection;
using Gameplay.GameControllers.Enemies.Framework.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Native attack hooks of synced enemies call this from their postfix with any component of the
/// enemy. On the scene authority it forwards the attack to followers as an EnemyAttack packet; a
/// follower replaying an authority attack (<see cref="EnemySyncHandler.IsReplayingRemoteAttack"/>)
/// and every non-synced enemy are ignored.
/// </summary>
internal static class EnemyAttackRelay
{
    internal static void NotifyIfAuthority(Component source)
    {
        if (source == null || !EnemySyncManager.IsConnected) return;
        Enemy enemy = source as Enemy;
        if (enemy == null) enemy = source.GetComponentInParent<Enemy>();
        if (!EnemySyncManager.TryGetHandler(enemy, out EnemySyncHandler handler) || handler.IsReplayingRemoteAttack) return;
        EnemySync sync = enemy.GetComponent<EnemySync>();
        if (sync == null || !sync.IsAuthority) return;
        sync.NotifyNativeAttackStarted();
    }
}

/// <summary>
/// Several behaviour trees run GetTarget once, under a Filter limited to one run, into the tree's
/// "target" variable and walk to it with Chase(Vector3), while their distance checks follow
/// Entity.Target live. Online the enemy kept walking to the first target (the cross crawler showed
/// it, user-observed, and has its own copy of this patch). Chase uses the live target instead:
/// EnemySync points Entity.Target at the committed player. Without a sync handler Entity.Target
/// stays the local Penitent, which is the cached target, so unsynced enemies are unchanged.
/// Trees checked in the prefab export: Nun, ShieldMaiden and Firethrower all have the cached
/// GetTarget and pass it to Chase(Vector3 position).
/// </summary>
[HarmonyPatch]
internal static class EnemyLiveChaseTargetPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Enemies.Nun.IA.NunBehaviour),
            nameof(Gameplay.GameControllers.Enemies.Nun.IA.NunBehaviour.Chase), new[] { typeof(Vector3) });
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Enemies.ShieldMaiden.IA.ShieldMaidenBehaviour),
            nameof(Gameplay.GameControllers.Enemies.ShieldMaiden.IA.ShieldMaidenBehaviour.Chase), new[] { typeof(Vector3) });
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Enemies.Firethrower.IA.FirethrowerBehaviour),
            nameof(Gameplay.GameControllers.Enemies.Firethrower.IA.FirethrowerBehaviour.Chase), new[] { typeof(Vector3) });
    }

    [HarmonyPrefix]
    private static void Prefix(EnemyBehaviour __instance, ref Vector3 position)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return;
        Transform target = __instance.GetTarget();
        if (target != null) position = target.position;
    }
}
