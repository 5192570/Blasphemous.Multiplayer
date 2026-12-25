using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Framework.Util;
using Gameplay.GameControllers.Enemies.ChasingHead.AI;
using Gameplay.GameControllers.Enemies.ChasingHead.Animator;
using Gameplay.GameControllers.Enemies.ChasingHead.Attack;
using Gameplay.GameControllers.Enemies.ChasingHead.Variation;
using Gameplay.GameControllers.Enemies.HeadThrower.AI;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;
using ChasingHeadEnemy = Gameplay.GameControllers.Enemies.ChasingHead.ChasingHead;
using HeadThrowerEnemy = Gameplay.GameControllers.Enemies.HeadThrower.HeadThrower;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the chasing head (ChasingHead, and the exploding variant), thrown by the
/// head thrower. Only the scene host's thrower spawns heads (HeadThrowerEnemySyncHandler); each head
/// gets an ID in the debug registry (<see cref="ChasingHeadSpawnSync"/>), so snapshots, hits and
/// deaths use the shared enemy paths.
///
/// Host: vanilla chase after EnemySync's target (the nearest player, puppet included). Guest: the
/// chase is blocked (ChasingHeadChasePatch) and the copy follows the host's snapshots; floating and
/// facing stay vanilla. A head only reacts to the local Penitent (ChasingHeadContactPatch): it hits
/// the player whose screen it touched, plays its death clip there, and that copy reports the death
/// (EnemyDeathSyncManager.ReportScriptedDeath) so every other copy dies too. An exploding head's
/// blast plays on every copy that plays the death clip and hurts only that copy's own Penitent.
/// </summary>
public sealed class ChasingHeadEnemySyncHandler : EnemySyncHandler
{
    private ChasingHeadEnemy _head;
    private bool _isAuthority = true;
    private bool _deathPlayed;

    protected override void OnAttach() => _head = Enemy as ChasingHeadEnemy;

    internal override bool IsWalking => false;
    // HURT is a trigger, not EntityStates.Hurt, so hits are broadcast from the damage itself.
    internal override bool SyncHitOnDamage => true;
    internal bool IsAuthority => _isAuthority;

    private bool IsGone => _head == null || _deathPlayed || _head.Status.Dead;

    internal override void SetAuthority(bool authority)
    {
        _isAuthority = authority;
        // Vanilla turns the trail on from Chase, which a guest copy never runs.
        if (!authority && _head != null && _head.GhostSprites != null) _head.GhostSprites.EnableGhostTrail = true;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_head != null && target != null && !IsGone) _head.SetTarget(target);
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking) { }

    internal override void ApplyRemoteHit(byte orientation)
    {
        // Guest copy: the HURT clip only; the host's knock-back arrives in its snapshots.
        if (IsGone) return;
        ChasingHeadAnimatorInyector inyector = FindInyector();
        if (inyector != null) inyector.Hurt();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        // Host copy after a guest's hit: vanilla ChasingHead.Damage without the life change.
        if (_head == null || _deathPlayed || _head.Behaviour == null || _head.DamageArea == null) return;
        if (dead)
        {
            _deathPlayed = true;
            _head.Behaviour.Death();
            return;
        }
        _head.Behaviour.Damage();
    }

    internal override void ApplyDeath()
    {
        if (_head == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_head.DamageArea != null && _head.DamageArea.DamageAreaCollider != null) _head.DamageArea.DamageAreaCollider.enabled = false;
        ChasingHeadAnimatorInyector inyector = FindInyector();
        // The death clip's exit destroys the head; with no animator there is nothing to play it.
        if (inyector != null) inyector.Death();
        else Object.Destroy(_head.gameObject);
    }

    // The head touched the local Penitent and vanilla started its death clip: the other copies die too.
    internal void OnLocalContact()
    {
        if (_head == null || _deathPlayed) return;
        _deathPlayed = true;
        EnemyDeathSyncManager.ReportScriptedDeath(_head, "head-contact");
    }

    private ChasingHeadAnimatorInyector FindInyector()
    {
        if (_head.Behaviour != null && _head.Behaviour.AnimatorInyector != null) return _head.Behaviour.AnimatorInyector;
        return _head.GetComponentInChildren<ChasingHeadAnimatorInyector>();
    }

    internal static bool IsGuestCopy(Component component)
    {
        if (!EnemySyncManager.IsConnected || component == null) return false;
        ChasingHeadEnemySyncHandler handler = component.GetComponentInParent<ChasingHeadEnemySyncHandler>();
        return handler != null ? !handler.IsAuthority : !ChasingHeadSpawnSync.IsLocalSceneHost();
    }
}

/// <summary>Head spawn announcements: the host's thrower names each head, guests create the same head.</summary>
internal static class ChasingHeadSpawnSync
{
    private const string HeadIdPrefix = DebugEnemyRegistry.IdPrefix + "HEAD|";
    private static int _nextHeadNumber;

    internal static bool IsLocalSceneHost()
    {
        string sceneName = Core.LevelManager.currentLevel == null ? null : Core.LevelManager.currentLevel.LevelName;
        return !string.IsNullOrEmpty(sceneName) && SceneAuthorityState.TryGet(sceneName, out string hostName, out long _) &&
            string.Equals(hostName, Main.Multiplayer?.PlayerName, System.StringComparison.Ordinal);
    }

    // Host side, right after vanilla SpawnHead created the head.
    internal static void AnnounceSpawn(HeadThrowerEnemy thrower, ChasingHeadEnemy head)
    {
        if (thrower == null || head == null || !EnemySyncManager.IsConnected) return;
        if (!EnemyDeathSyncManager.TryGetSyncIdentity(thrower, out string sceneName, out string throwerId, out int generation)) return;
        if (!SceneAuthorityState.TryGet(sceneName, out string hostName, out long epoch) ||
            !string.Equals(hostName, Main.Multiplayer.PlayerName, System.StringComparison.Ordinal)) return;
        // The player name keeps IDs unique when the host changes mid-scene.
        string headId = HeadIdPrefix + Main.Multiplayer.PlayerName + "|" + (++_nextHeadNumber);
        DebugEnemyRegistry.Register(sceneName, headId, head);
        Main.Multiplayer.NetworkManager.SendEnemyHeadSpawn(sceneName, throwerId, generation, epoch, headId, head.transform.position);
        if (EnemyDiagnostics.EnableHeadSpawnDiagnostics)
            SharedDiagnosticLogger.Info($"[HeadSync] Spawned head={headId}, thrower={throwerId}, scene={sceneName}");
    }

    // Guest side.
    internal static void ApplyRemoteSpawn(string sourcePlayerName, string sceneName, string throwerId, int generation, long epoch, string headId, Vector2 position)
    {
        if (Core.LevelManager.currentLevel == null || Core.LevelManager.currentLevel.LevelName != sceneName ||
            !DebugEnemyRegistry.IsDebugId(headId) || DebugEnemyRegistry.TryGetEnemy(sceneName, headId, out Enemy _)) return;
        // The same packet announces a Reek leader's summons.
        bool resolved = EnemyDeathSyncManager.TryResolveSyncEnemy(sceneName, throwerId, out Enemy enemy);
        if (resolved && enemy is Gameplay.GameControllers.Enemies.ReekLeader.ReekLeader leader)
        {
            if (!leader.Status.Dead) ReekSpawnSync.CreateRemote(leader, sceneName, headId, position);
            return;
        }
        if (!resolved || !(enemy is HeadThrowerEnemy thrower) ||
            thrower.Status.Dead || !EnemyDeathSyncManager.TryGetSyncIdentity(thrower, out string _, out string _, out int localGeneration) ||
            localGeneration != generation)
        {
            SharedDiagnosticLogger.Warn($"[HeadSync] Dropped head={headId}: thrower={throwerId} not found here, source={sourcePlayerName}");
            return;
        }
        HeadThrowerBehaviour behaviour = thrower.GetComponentInChildren<HeadThrowerBehaviour>();
        if (behaviour == null || behaviour.HeadPrefab == null) return;

        GameObject headObject = Object.Instantiate(behaviour.HeadPrefab, position, Quaternion.identity);
        ChasingHeadEnemy head = headObject == null ? null : headObject.GetComponent<ChasingHeadEnemy>();
        if (head == null) return;
        behaviour.AddSpawnedHeadToList(headObject);
        head.OwnHeadThrower = thrower;
        // Facing only: a guest copy never chases. EnemySync replaces it with the nearest player.
        if (Core.Logic.Penitent != null) head.SetTarget(Core.Logic.Penitent.gameObject);
        DebugEnemyRegistry.Register(sceneName, headId, head);
        if (EnemyDiagnostics.EnableHeadSpawnDiagnostics)
            SharedDiagnosticLogger.Info($"[HeadSync] Created head={headId} from {sourcePlayerName}, thrower={throwerId}");
    }
}

// Vanilla OnStart picks the float direction at random, so two copies of one head drew different
// loops around the same synced position. Online, both copies take it from the head's ID instead.
[HarmonyPatch(typeof(ChasingHeadBehaviour), nameof(ChasingHeadBehaviour.OnStart))]
internal static class ChasingHeadFloatDirectionPatch
{
    private static readonly System.Reflection.FieldInfo ClockWise = AccessTools.Field(typeof(ChasingHeadBehaviour), "_clockWise");

    private static void Postfix(ChasingHeadBehaviour __instance)
    {
        if (!EnemySyncManager.IsConnected || ClockWise == null || Core.LevelManager.currentLevel == null) return;
        ChasingHeadEnemy head = __instance.GetComponent<ChasingHeadEnemy>();
        if (head == null || !DebugEnemyRegistry.TryGetId(Core.LevelManager.currentLevel.LevelName, head, out string headId)) return;
        // Own hash: the same on both clients whatever the runtime's string hashing does.
        int hash = 0;
        foreach (char c in headId) hash = hash * 31 + c;
        bool clockWise = (hash & 1) == 0;
        ClockWise.SetValue(__instance, clockWise);
        if (EnemyDiagnostics.EnableHeadSpawnDiagnostics)
            SharedDiagnosticLogger.Info($"[HeadSync] Float direction head={headId}, clockWise={clockWise}");
    }
}

// Guest copies follow the host's snapshots instead of chasing.
[HarmonyPatch(typeof(ChasingHeadBehaviour), nameof(ChasingHeadBehaviour.Chase))]
internal static class ChasingHeadChasePatch
{
    private static bool Prefix(ChasingHeadBehaviour __instance) => !ChasingHeadEnemySyncHandler.IsGuestCopy(__instance);
}

// A head only reacts to the local Penitent: a puppet stands for a player whose own copy of the head
// hits them on their screen. When vanilla takes the contact, the other copies are told.
[HarmonyPatch(typeof(ChasingHeadAttack), "AttackAreaOnStay")]
internal static class ChasingHeadContactPatch
{
    private static bool Prefix(ChasingHeadAttack __instance, Collider2DParam e, out bool __state)
    {
        __state = __instance.EntityAttacked;
        return HeadContact.Allows(e);
    }

    private static void Postfix(ChasingHeadAttack __instance, bool __state)
    {
        if (!__state && __instance.EntityAttacked) HeadContact.Report(__instance);
    }
}

[HarmonyPatch(typeof(ExplodingHeadAttack), "AttackAreaOnStay")]
internal static class ExplodingHeadContactPatch
{
    private static bool Prefix(ExplodingHeadAttack __instance, Collider2DParam e, out bool __state)
    {
        __state = __instance.EntityAttacked;
        return HeadContact.Allows(e);
    }

    private static void Postfix(ExplodingHeadAttack __instance, bool __state)
    {
        if (!__state && __instance.EntityAttacked) HeadContact.Report(__instance);
    }
}

internal static class HeadContact
{
    internal static bool Allows(Collider2DParam e)
    {
        if (!EnemySyncManager.IsConnected) return true;
        if (e == null || e.Collider2DArg == null || Core.Logic.Penitent == null) return false;
        Transform touched = e.Collider2DArg.transform;
        return touched == Core.Logic.Penitent.transform || touched.IsChildOf(Core.Logic.Penitent.transform);
    }

    internal static void Report(Component attack)
    {
        if (!EnemySyncManager.IsConnected || attack == null) return;
        ChasingHeadEnemySyncHandler handler = attack.GetComponentInParent<ChasingHeadEnemySyncHandler>();
        if (handler != null) handler.OnLocalContact();
    }
}
