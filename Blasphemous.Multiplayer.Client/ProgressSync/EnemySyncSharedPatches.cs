using System.Collections.Generic;
using System.Reflection;
using Blasphemous.Multiplayer.Client.Coop;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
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
/// Player lookups for handlers that aim a follower copy's local projectile. The authority's packet
/// carries no target, so a follower picks the player the authority most likely chose: the nearest
/// one (EnemySync commits the authority to the nearest player), preferring the side the copy faces,
/// since the authority turns to its target before it attacks.
/// </summary>
internal static class EnemyPlayerTargets
{
    internal static GameObject NearestPreferringFacing(Vector3 origin, EntityOrientation facing)
    {
        GameObject bestAhead = null;
        GameObject bestAny = null;
        float bestAheadDistance = float.MaxValue;
        float bestAnyDistance = float.MaxValue;

        void Consider(GameObject player)
        {
            // Downed players are not targets.
            if (player == null || !player.activeInHierarchy || !CoopDeathManager.IsTargetable(player)) return;
            Vector3 position = player.transform.position;
            float distance = Vector2.Distance(origin, position);
            if (distance < bestAnyDistance)
            {
                bestAny = player;
                bestAnyDistance = distance;
            }
            bool ahead = facing == EntityOrientation.Left ? position.x <= origin.x : position.x >= origin.x;
            if (ahead && distance < bestAheadDistance)
            {
                bestAhead = player;
                bestAheadDistance = distance;
            }
        }

        if (Core.Logic.Penitent != null) Consider(Core.Logic.Penitent.gameObject);
        if (Main.Multiplayer != null && Main.Multiplayer.OtherPlayerManager != null)
        {
            foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
            {
                if (player != null) Consider(player.gameObject);
            }
        }
        return bestAhead != null ? bestAhead : bestAny;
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
