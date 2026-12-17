using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.HeadThrower.AI;
using Gameplay.GameControllers.Enemies.HeadThrower.Animator;
using Gameplay.GameControllers.Entities;
using UnityEngine;
using HeadThrowerEnemy = Gameplay.GameControllers.Enemies.HeadThrower.HeadThrower;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the head thrower (<see cref="HeadThrowerEnemy"/>, EN09: prefab HeadThrower
/// throws chasing heads, HeadThrower_Exploding throws exploding heads).
///
/// The thrower itself never moves or attacks. Its behaviour's OnUpdate spawns a head every
/// SpawningInterval while Entity.Target is within MinDistanceBeforeSpawn, up to MaxHeadSpawned alive
/// (its behaviour tree component is disabled in the prefab). A head is a separate enemy that flies
/// after the target it was given and hurts it on contact.
///
/// Online, only the scene host's copy spawns heads, measuring the distance to EnemySync's committed
/// target (a puppet included) and sending the head after it. Each head is announced with an ID
/// (ChasingHeadSpawnSync) and guests create the same head, synced by ChasingHeadEnemySyncHandler.
/// Guest copies never spawn (HeadThrowerSpawnPatch). The thrower's life, hits and death are synced
/// as usual: a hit plays HURT, flashes and delays the next head on every copy, as vanilla does on the
/// copy that was hit; the death clip's exit destroys the thrower. Not executable.
/// </summary>
public sealed class HeadThrowerEnemySyncHandler : EnemySyncHandler
{
    private HeadThrowerEnemy _thrower;
    private HeadThrowerBehaviour _behaviour;
    private bool _deathPlayed;
    private bool _isAuthority = true;

    protected override void OnAttach()
    {
        _thrower = Enemy as HeadThrowerEnemy;
        if (_thrower == null) return;
        _behaviour = _thrower.GetComponentInChildren<HeadThrowerBehaviour>();
        KeepLocalTarget();
    }

    internal override bool IsWalking => false;
    // HURT is a trigger, not EntityStates.Hurt, so hits are broadcast from the damage itself.
    internal override bool SyncHitOnDamage => true;

    private bool IsDead => _thrower == null || _thrower.Status.Dead;

    private void KeepLocalTarget()
    {
        if (_thrower != null && Core.Logic.Penitent != null) _thrower.Target = Core.Logic.Penitent.gameObject;
    }

    internal bool IsAuthority => _isAuthority;

    // The local Penitent stays a valid default until EnemySync commits a target.
    internal override void SetAuthority(bool authority)
    {
        _isAuthority = authority;
        KeepLocalTarget();
    }

    // The spawner measures its distance to Entity.Target and gives it to each head.
    internal override void SetTarget(GameObject target)
    {
        if (_thrower == null) return;
        if (target != null) _thrower.Target = target;
        else KeepLocalTarget();
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_thrower == null || IsDead) return;
        _thrower.entityCurrentState = (EntityStates)state;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_thrower.Status.Orientation != facing) _thrower.SetOrientation(facing);
    }

    internal override void ApplyRemoteHit(byte orientation) => PlayHit();

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_thrower == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        PlayHit();
    }

    // Vanilla HeadThrower.Damage without the life change: Behaviour.Damage() (spawn timer reset, HURT)
    // and the flash. The behaviour's references are set in its OnStart, hence the inyector check.
    private void PlayHit()
    {
        if (_thrower == null || IsDead) return;
        if (_behaviour != null && _behaviour.AnimatorInyector != null) _behaviour.Damage();
        if (_thrower.ColorFlash != null) _thrower.ColorFlash.TriggerColorFlash();
    }

    internal override void ApplyDeath()
    {
        // Vanilla plays DEATH from Behaviour.Damage(); the clip's exit destroys the thrower. The
        // spawner is turned off so no head appears during the clip.
        if (_thrower == null || _deathPlayed) return;
        _deathPlayed = true;
        if (_behaviour != null) _behaviour.enabled = false;
        HeadThrowerAnimatorInyector animatorInyector = _behaviour != null && _behaviour.AnimatorInyector != null
            ? _behaviour.AnimatorInyector
            : _thrower.GetComponentInChildren<HeadThrowerAnimatorInyector>();
        if (animatorInyector != null) animatorInyector.Death();
    }
}

// Online, only the scene host's thrower spawns heads; it announces each one to the guests.
[HarmonyLib.HarmonyPatch(typeof(HeadThrowerBehaviour), nameof(HeadThrowerBehaviour.SpawnHead))]
internal static class HeadThrowerSpawnPatch
{
    private static readonly System.Reflection.FieldInfo SpawnedHeadList =
        HarmonyLib.AccessTools.Field(typeof(HeadThrowerBehaviour), "_spawnedHeadList");

    private static bool Prefix(HeadThrowerBehaviour __instance, out int __state)
    {
        __state = __instance.SpawnedHeadAmount;
        if (!EnemySyncManager.IsConnected) return true;
        HeadThrowerEnemySyncHandler handler = __instance.GetComponentInParent<HeadThrowerEnemySyncHandler>();
        return handler != null ? handler.IsAuthority : ChasingHeadSpawnSync.IsLocalSceneHost();
    }

    private static void Postfix(HeadThrowerBehaviour __instance, int __state)
    {
        if (!EnemySyncManager.IsConnected || __instance.SpawnedHeadAmount <= __state) return;
        HeadThrowerEnemy thrower = __instance.GetComponentInParent<HeadThrowerEnemy>();
        // Vanilla adds the new head last.
        var heads = SpawnedHeadList == null ? null : SpawnedHeadList.GetValue(__instance) as System.Collections.Generic.List<GameObject>;
        GameObject newest = heads == null || heads.Count == 0 ? null : heads[heads.Count - 1];
        if (newest == null) return;
        ChasingHeadSpawnSync.AnnounceSpawn(thrower, newest.GetComponent<Gameplay.GameControllers.Enemies.ChasingHead.ChasingHead>());
    }
}
