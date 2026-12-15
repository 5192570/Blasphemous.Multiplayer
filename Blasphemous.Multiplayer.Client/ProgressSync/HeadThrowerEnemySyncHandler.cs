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
/// after the target it was given and hurts it on contact. Heads are not synced: they are spawned at
/// run time with no spawn identity, and only a collider trips their attack, so a head sent after a
/// puppet would hover on it, harmless, and still count against the limit.
///
/// Online, every copy therefore keeps the vanilla spawner running against its own local Penitent:
/// each player is chased by heads spawned for them on their own client, which the other player does
/// not see. Entity.Target stays the local Penitent on every copy (EnemySync's committed target is not
/// used). The thrower's life, hits and death are synced as usual: a hit plays HURT, flashes and delays
/// the next head on every copy, as vanilla does on the copy that was hit; the death clip's exit
/// destroys the thrower. Not executable.
/// </summary>
public sealed class HeadThrowerEnemySyncHandler : EnemySyncHandler
{
    private HeadThrowerEnemy _thrower;
    private HeadThrowerBehaviour _behaviour;
    private bool _deathPlayed;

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

    // Every copy spawns heads for its own player, so authority changes nothing here.
    internal override void SetAuthority(bool authority) => KeepLocalTarget();

    // The spawner measures its distance to Entity.Target and gives it to each head: always the local
    // Penitent, whichever player EnemySync committed to.
    internal override void SetTarget(GameObject target) => KeepLocalTarget();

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
