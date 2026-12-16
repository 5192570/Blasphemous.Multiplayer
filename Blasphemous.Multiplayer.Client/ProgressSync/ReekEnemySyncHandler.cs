using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.Enemies.ExplodingEnemy;
using Gameplay.GameControllers.Enemies.ExplodingEnemy.Animator;
using Gameplay.GameControllers.Entities;
using Blasphemous.Multiplayer.Client.Network;
using System.Collections;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Reek (the ExplodingEnemy class, spawn target reek).
///
/// Like the Fool, a behaviour tree walks it toward Enemy.Target and it hurts by touch: its
/// AttackArea hits whoever stands in it, on every copy, so a follower's contact hits its local
/// Penitent without help. Differences from the Fool:
/// - Turning sets the facing without flipping the sprite and plays TURN; the clip's exit flips it.
///   Followers do the same when a snapshot's facing changes, so the turn shows on every screen.
/// - Death does not drop a corpse: ExplodingEnemyBehaviour.Damage plays CHARGE_EXPLOSION, the
///   Explode clip fires the area attack (heavy, full strength) and its exit destroys the object.
///   Every copy explodes; puppets have no collider, so each blast hits only its local Penitent.
/// - ExplodingEnemy.OnUpdate stops the AI and plays VANISH (then destroys the object) after two
///   seconds off this client's camera. Online the host's camera is not every player's, so a synced
///   reek a guest is fighting would vanish on the host; that despawn is skipped online.
///
/// ExplodingEnemyBehaviour.ExplodingEnemy is set only in its OnStart, and Damage/StopMovement use
/// it, so the handler sets it for a follower whose behaviour never started.
/// </summary>
public sealed class ReekEnemySyncHandler : EnemySyncHandler
{
    private static readonly int HurtTrigger = Animator.StringToHash("HURT");
    private static readonly int TurnTrigger = Animator.StringToHash("TURN");
    private static readonly int VanishTrigger = Animator.StringToHash("VANISH");
    private static readonly int ChargeExplosionTrigger = Animator.StringToHash("CHARGE_EXPLOSION");
    private static readonly int ChargeExplosionState = Animator.StringToHash("ChargeExplosion");

    private ExplodingEnemy _reek;
    private Gameplay.GameControllers.Enemies.ExplodingEnemy.AI.ExplodingEnemyBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;

    protected override void OnAttach()
    {
        _reek = Enemy as ExplodingEnemy;
        if (_reek == null) return;
        _behaviour = _reek.GetComponent<Gameplay.GameControllers.Enemies.ExplodingEnemy.AI.ExplodingEnemyBehaviour>();
        if (_behaviour != null && _behaviour.ExplodingEnemy == null) _behaviour.ExplodingEnemy = _reek;
    }

    internal override bool IsWalking => _reek != null && _reek.Input != null && Mathf.Abs(_reek.Input.HorizontalInput) > 0.01f;
    // ExplodingEnemy never enters EntityStates.Hurt, so followers need the hit cue for HURT.
    internal override bool SyncHitOnDamage => true;

    private bool IsDead => _reek == null || _reek.Status.Dead;

    private ExplodingEnemyAnimatorInyector Injector => _reek == null ? null : _reek.AnimatorInyector;

    internal override void SetAuthority(bool authority)
    {
        if (_reek == null || _behaviour == null) return;
        _isAuthority = authority;
        _behaviour.EnableBehaviourOnLoad = authority;
        if (!authority)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
            if (Core.Logic.Penitent != null) _reek.Target = Core.Logic.Penitent.gameObject;
        }
        _behaviour.enabled = authority;
    }

    internal override void SetTarget(GameObject target)
    {
        if (_reek != null && target != null) _reek.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (_reek == null || IsDead) return;
        _reek.entityCurrentState = (EntityStates)state;
        ExplodingEnemyAnimatorInyector injector = Injector;
        EntityOrientation facing = (EntityOrientation)orientation;
        if (_reek.Status.Orientation != facing)
        {
            // Vanilla LookAtTarget: set facing, keep the sprite, and let the TURN clip flip it.
            _reek.SetOrientation(facing, allowFlipRenderer: injector == null);
            if (injector != null) injector.TurnAround();
        }
        if (injector == null) return;
        if (walking) injector.Walk();
        else injector.StopWalk();
    }

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (_isAuthority || IsDead || Injector == null) return;
        Injector.Damage();
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (_reek == null) return;
        if (dead)
        {
            ApplyDeath();
            return;
        }
        if (Injector != null) Injector.Damage();
    }

    internal override void ApplyDeath()
    {
        // Vanilla Damage(Hit) plays CHARGE_EXPLOSION on the killing hit. A copy killed by a sync
        // message gets nothing, so the explosion is started here, once.
        //
        // It is played directly rather than through the trigger. On a guest who landed the killing
        // hit, the local copy is not dead yet when the hit lands (its death waits for the host), so
        // vanilla answers that hit with HURT instead. Seen in game: the copy was already in Hurt,
        // so that HURT stayed pending, the CHARGE_EXPLOSION trigger set when the death arrived was
        // never taken, and the copy went back to Idle and stood there dead. Vanilla never has a
        // pending reaction at the moment of death, so the pending ones are cleared first; the
        // CHARGE_EXPLOSION trigger is cleared too, or Any State would restart the charge from
        // Explode.
        if (_reek == null) return;
        if (_behaviour != null)
        {
            _behaviour.StopBehaviour();
            _behaviour.StopMovement();
        }
        SharedDiagnosticLogger.Info($"[ReekDeathDiag] ApplyDeath enemyInstance={_reek.GetInstanceID()}, authority={_isAuthority}, deathPlayed={_deathPlayed}, injector={(Injector != null)}, {DescribeAnimator()}, time={Time.realtimeSinceStartup:0.000}");
        if (_deathPlayed || Injector == null) return;
        _deathPlayed = true;
        Animator animator = _reek.Animator;
        if (animator == null)
        {
            Injector.ChargeExplosion();
            return;
        }
        animator.ResetTrigger(HurtTrigger);
        animator.ResetTrigger(TurnTrigger);
        animator.ResetTrigger(VanishTrigger);
        animator.ResetTrigger(ChargeExplosionTrigger);
        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        if (!current.IsName("ChargeExplosion") && !current.IsName("Explode"))
            animator.Play(ChargeExplosionState, 0, 0f);
        // Temporary: the guest's copy was seen standing after a synced death (no explosion).
        // One look half a second later says whether the trigger was taken.
        if (isActiveAndEnabled) StartCoroutine(LogDeathProgress());
    }

    private IEnumerator LogDeathProgress()
    {
        yield return new WaitForSeconds(0.5f);
        if (_reek == null) yield break;
        SharedDiagnosticLogger.Info($"[ReekDeathDiag] 0.5 s after ApplyDeath enemyInstance={_reek.GetInstanceID()}, dead={_reek.Status.Dead}, {DescribeAnimator()}, time={Time.realtimeSinceStartup:0.000}");
    }

    private string DescribeAnimator()
    {
        Animator animator = _reek == null ? null : _reek.Animator;
        if (animator == null) return "animator=null";
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        string[] names = { "Spawn", "Idle", "Walk", "TurnAround", "Hurt", "ChargeExplosion", "Explode", "Vanish" };
        string state = "?";
        foreach (string name in names)
            if (info.IsName(name)) { state = name; break; }
        return $"animatorEnabled={animator.enabled}, active={animator.gameObject.activeInHierarchy}, state={state}, stateTime={info.normalizedTime:0.00}, inTransition={animator.IsInTransition(0)}";
    }

    internal bool DeathPlayed => _deathPlayed;

    /// <summary>Vanilla Damage already played CHARGE_EXPLOSION on a local killing hit.</summary>
    internal void NoteNativeDeath()
    {
        if (!_deathPlayed && _reek != null)
            SharedDiagnosticLogger.Info($"[ReekDeathDiag] Native death (local killing hit) enemyInstance={_reek.GetInstanceID()}, authority={_isAuthority}, {DescribeAnimator()}, time={Time.realtimeSinceStartup:0.000}");
        _deathPlayed = true;
    }
}

/// <summary>A local killing hit runs vanilla Damage, which charges the explosion itself.</summary>
[HarmonyLib.HarmonyPatch(typeof(ExplodingEnemy), nameof(ExplodingEnemy.Damage), new[] { typeof(Hit) })]
internal static class ReekNativeDeathPatch
{
    [HarmonyLib.HarmonyPostfix]
    private static void Postfix(ExplodingEnemy __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        ReekEnemySyncHandler handler = __instance.GetComponent<ReekEnemySyncHandler>();
        if (handler != null) handler.NoteNativeDeath();
    }
}

/// <summary>
/// ExplodingEnemy.OnUpdate despawns a reek after two seconds off this client's camera. Online, a
/// synced reek must not vanish because the host is looking elsewhere, so the VANISH is skipped.
/// It runs once per reek (OnUpdate sets IsFalling first, which stops it retrying); the AI it
/// stopped restarts on its own when the target comes in range. Summoned reeks (a ReekLeader's
/// pool) have no sync identity and keep vanilla behaviour, as does the leader's death vanish.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(ExplodingEnemyAnimatorInyector), nameof(ExplodingEnemyAnimatorInyector.Vanish))]
internal static class ReekOnlineVanishPatch
{
    [HarmonyLib.HarmonyPrefix]
    private static bool Prefix(ExplodingEnemyAnimatorInyector __instance)
    {
        if (!EnemySyncManager.IsConnected || __instance == null) return true;
        // OwnerEntity is protected; the reek is the injector's parent entity.
        ExplodingEnemy reek = __instance.GetComponentInParent<ExplodingEnemy>();
        if (reek == null || reek.IsSummoned) return true;
        ReekEnemySyncHandler handler = reek.GetComponent<ReekEnemySyncHandler>();
        if (handler == null) return true;
        // A dead reek explodes and destroys itself; a late off-camera VANISH would cut the
        // explosion short (seen in game on a guest far from the reek). Checked before the
        // identity, which moves on to the next generation when the death is committed. Before
        // its death plays, a dead reek keeps vanilla behaviour.
        if (reek.Status.Dead) return !handler.DeathPlayed;
        if (!EnemyDeathSyncManager.TryGetSyncIdentity(reek, out string _, out string _, out int _)) return true;
        return false;
    }
}
