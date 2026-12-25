using Blasphemous.Multiplayer.Client.Network;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Effects.Entity;
using Gameplay.GameControllers.Enemies.ReekLeader.AI;
using Gameplay.GameControllers.Enemies.ReekLeader.Attack;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using ExplodingEnemy = Gameplay.GameControllers.Enemies.ExplodingEnemy.ExplodingEnemy;
using ReekLeaderEnemy = Gameplay.GameControllers.Enemies.ReekLeader.ReekLeader;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the big Reek spawner (<see cref="ReekLeaderEnemy"/>, EN18, the Cistern).
///
/// It never moves. Its behaviour's OnUpdate summons a Reek at one of the room's ReekSpawnPoints
/// every few seconds. Online only the authority summons, placing the Reek near the player it is
/// committed to (vanilla used the local Penitent), and announces each one (<see cref="ReekSpawnSync"/>)
/// so followers create the same Reek under the same ID. The summoned Reeks are then ordinary synced
/// Reeks. A follower's behaviour update is skipped; it casts when an announcement arrives.
/// </summary>
public sealed class ReekLeaderEnemySyncHandler : EnemySyncHandler
{
    private static readonly int HurtTrigger = Animator.StringToHash("HURT");
    private static readonly int CastTrigger = Animator.StringToHash("CAST");

    private ReekLeaderEnemy _leader;
    private ReekLeaderBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        // Online nothing is the authority until it is decided, or it could summon unannounced.
        _isAuthority = !EnemySyncManager.IsConnected;
        _leader = Enemy as ReekLeaderEnemy;
        if (_leader != null) _behaviour = _leader.GetComponentInChildren<ReekLeaderBehaviour>();
    }

    internal override bool IsWalking => false;
    // HURT is a trigger, not EntityStates.Hurt, so hits are broadcast from the damage itself.
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;

    private bool IsDead => _leader == null || _leader.Status.Dead;

    internal override void SetAuthority(bool authority) => _isAuthority = authority;

    internal override void SetTarget(GameObject target)
    {
        if (_leader != null && target != null) _leader.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_leader == null || IsDead) return;
        _leader.entityCurrentState = (EntityStates)state;
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead || _behaviour == null || _behaviour.ReekLeader == null) return;
        _behaviour.Damage();
        _leader.GetComponentInChildren<ColorFlash>()?.TriggerColorFlash();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // The death state's behaviour destroys the object; OnDeath makes its Reeks vanish.
        if (_behaviour == null || _behaviour.ReekLeader == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_leader.DamageArea != null && _leader.DamageArea.DamageAreaCollider != null)
            _leader.DamageArea.DamageAreaCollider.enabled = false;
        if (_leader.Animator != null)
        {
            _leader.Animator.ResetTrigger(HurtTrigger);
            _leader.Animator.ResetTrigger(CastTrigger);
        }
        _behaviour.Death();
    }

    /// <summary>Vanilla Damage already played the death on a local killing hit.</summary>
    internal void NoteNativeDeath() => _deathPlayed = true;
}

/// <summary>Reek announcements. They travel in the head-spawn packet (leader ID in place of the thrower).</summary>
internal static class ReekSpawnSync
{
    private const string ReekIdPrefix = DebugEnemyRegistry.IdPrefix + "REEK|";
    private static int _nextReekNumber;
    private static bool _creatingRemote;

    // Authority side, right after vanilla InstanceReek created the Reek.
    internal static void AnnounceSpawn(ReekLeaderEnemy leader, GameObject reekObject)
    {
        if (_creatingRemote || leader == null || reekObject == null || !EnemySyncManager.IsConnected) return;
        ExplodingEnemy reek = reekObject.GetComponentInChildren<ExplodingEnemy>();
        if (reek == null || !EnemyDeathSyncManager.TryGetSyncIdentity(leader, out string sceneName, out string leaderId, out int generation)) return;
        if (!SceneAuthorityState.TryGet(sceneName, out string hostName, out long epoch) ||
            !string.Equals(hostName, Main.Multiplayer.PlayerName, System.StringComparison.Ordinal)) return;
        string reekId = ReekIdPrefix + Main.Multiplayer.PlayerName + "|" + (++_nextReekNumber);
        DebugEnemyRegistry.Register(sceneName, reekId, reek);
        Main.Multiplayer.NetworkManager.SendEnemyHeadSpawn(sceneName, leaderId, generation, epoch, reekId, reekObject.transform.position);
    }

    // Follower side.
    internal static void CreateRemote(ReekLeaderEnemy leader, string sceneName, string reekId, Vector2 position)
    {
        ReekLeaderBehaviour behaviour = leader.GetComponentInChildren<ReekLeaderBehaviour>();
        ReekSpawner spawner = behaviour == null ? null : behaviour.ReekSpawner;
        if (spawner == null) return;

        GameObject reekObject;
        _creatingRemote = true;
        try { reekObject = spawner.InstanceReek(position); }
        finally { _creatingRemote = false; }
        ExplodingEnemy reek = reekObject == null ? null : reekObject.GetComponentInChildren<ExplodingEnemy>();
        if (reek == null) return;
        DebugEnemyRegistry.Register(sceneName, reekId, reek);

        // Vanilla frees the spawn point by the Reek's instance ID when it is gone, and throws if no
        // point holds it.
        ReekSpawnPoint nearest = null;
        float best = float.MaxValue;
        bool nearestFree = false;
        foreach (ReekSpawnPoint point in spawner.ReekSpawnPoints)
        {
            if (point == null) continue;
            // An earlier Reek may still hold a point; overwriting its ID would make its disposal throw.
            bool free = point.SpawnedEntityId == 0;
            if (nearestFree && !free) continue;
            float distance = Vector2.Distance(point.transform.position, position);
            if ((free && !nearestFree) || distance < best) { best = distance; nearest = point; nearestFree = free; }
        }
        if (nearest != null) nearest.SpawnedEntityId = reekObject.GetInstanceID();
        if (leader.AnimatorInyector != null) leader.AnimatorInyector.Spawn();
    }
}

/// <summary>A follower's leader does not summon on its own.</summary>
[HarmonyPatch(typeof(ReekLeaderBehaviour), nameof(ReekLeaderBehaviour.OnUpdate))]
internal static class ReekLeaderFollowerUpdatePatch
{
    [HarmonyPrefix]
    private static bool Prefix(ReekLeaderBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected) return true;
        ReekLeaderEnemySyncHandler handler = __instance.GetComponentInParent<ReekLeaderEnemySyncHandler>();
        return handler == null || handler.IsAuthority;
    }
}

[HarmonyPatch(typeof(ReekSpawner), nameof(ReekSpawner.InstanceReek))]
internal static class ReekSpawnAnnouncePatch
{
    [HarmonyPostfix]
    private static void Postfix(ReekSpawner __instance, GameObject __result)
    {
        if (!EnemySyncManager.IsConnected) return;
        ReekSpawnSync.AnnounceSpawn(__instance.GetComponentInParent<ReekLeaderEnemy>(), __result);
    }
}

/// <summary>Online the offensive summon goes near the committed player, not always the local one.</summary>
[HarmonyPatch(typeof(ReekSpawner), nameof(ReekSpawner.GetPlayerClosestReekSpawnPoint))]
internal static class ReekSpawnNearTargetPatch
{
    private static readonly System.Reflection.MethodInfo Nearest =
        AccessTools.Method(typeof(ReekSpawner), "GetNearestReekSpawnPoint", new[] { typeof(Vector3) });

    [HarmonyPrefix]
    private static bool Prefix(ReekSpawner __instance, ref ReekSpawnPoint __result)
    {
        if (!EnemySyncManager.IsConnected || Nearest == null) return true;
        ReekLeaderEnemy leader = __instance.GetComponentInParent<ReekLeaderEnemy>();
        if (leader == null || leader.Target == null) return true;
        __result = Nearest.Invoke(__instance, new object[] { leader.Target.transform.position }) as ReekSpawnPoint;
        return false;
    }
}

/// <summary>A local killing hit runs vanilla Damage, which plays the death itself.</summary>
[HarmonyPatch(typeof(ReekLeaderEnemy), nameof(ReekLeaderEnemy.Damage), new[] { typeof(Hit) })]
internal static class ReekLeaderNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(ReekLeaderEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        __instance.GetComponent<ReekLeaderEnemySyncHandler>()?.NoteNativeDeath();
    }
}
