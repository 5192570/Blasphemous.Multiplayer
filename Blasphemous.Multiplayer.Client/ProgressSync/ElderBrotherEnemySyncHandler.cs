using System.Reflection;
using Framework.FrameworkCore;
using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.ElderBrother;
using Gameplay.GameControllers.Bosses.Quirce.Attack;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the first boss, the Warden of the Silent Sorrow (<see cref="ElderBrother"/>).
///
/// Vanilla is a two-action loop (jump slam, ground smash) run by a tree that calls
/// <c>LaunchRandomAction</c> when the boss is available. Each client plays the intro from its own
/// scene script. After that the scene authority picks every action and announces its two beats as
/// prop events (wind-up, then launch or smash, with the position). Followers replay them with the
/// vanilla attack components, so the airborne hit, the landing and the ground areas hit their own
/// player locally. A follower's tree keeps ticking but its <c>LaunchAction</c> is refused, so a
/// copy promoted to authority carries on with nothing to restart.
///
/// The target of a jump is the authority's committed player, not always its own Penitent.
/// Protocol: no new message. The events use EnemyPropEvent op 0 (authority only) with
/// index = sequence * 8 + kind.
/// </summary>
public sealed class ElderBrotherEnemySyncHandler : EnemySyncHandler
{
    private const int JumpWindUp = 1;
    private const int JumpLaunch = 2;
    private const int SmashWindUpRight = 3;
    private const int SmashWindUpLeft = 4;
    private const int SmashRight = 5;
    private const int SmashLeft = 6;
    // Vanilla: 0.65 s before the intro jump and 1 s after it (ElderBrotherBehaviour.JumpIntroCoroutine).
    private const float IntroFixedSeconds = 1.65f;
    private const float PromotionPause = 1.5f;

    private static readonly MethodInfo StartWaitingPeriod =
        AccessTools.Method(typeof(ElderBrotherBehaviour), "StartWaitingPeriod");

    private ElderBrother _boss;
    private ElderBrotherBehaviour _behaviour;
    private bool _isAuthority = true;
    private bool _deathPlayed;
    private int _sequence;
    private float _introUntil;
    private float _jumpUntil;
    private Coroutine _jumpReplay;

    protected override void OnAttach()
    {
        _boss = Enemy as ElderBrother;
        if (_boss == null) return;
        _behaviour = _boss.GetComponent<ElderBrotherBehaviour>();
    }

    private bool IsDead => _boss == null || _behaviour == null || _boss.Status.Dead;

    internal override bool IsWalking => false;
    internal override bool SyncHitOnDamage => true;
    // Intro and jumps move the boss along their own curve on every copy.
    internal override bool HoldsFollowerPosition => Time.time < _introUntil || Time.time < _jumpUntil;

    internal bool IsFollowerCopy => !_isAuthority && EnemySyncManager.IsConnected;

    internal override void SetAuthority(bool authority)
    {
        bool promoted = authority && !_isAuthority;
        _isAuthority = authority;
        // The jump that was being wound up never comes. One already in the air lands by itself.
        if (promoted && !IsDead && _jumpReplay == null && Time.time >= _introUntil) _boss.AnimatorInyector.SetMidAir(false);
        // A copy that just took over would attack at once, possibly in the middle of a replay.
        if (promoted && !IsDead && _behaviour.currentState == ElderBrotherBehaviour.BOSS_STATES.AVAILABLE_FOR_ACTION)
            StartWaitingPeriod?.Invoke(_behaviour, new object[] { PromotionPause });
    }

    internal override void SetTarget(GameObject target)
    {
        if (_boss != null && target != null) _boss.Target = target;
    }

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead || HoldsFollowerPosition) return;
        _boss.entityCurrentState = (EntityStates)state;
        Face((EntityOrientation)orientation);
    }

    private void Face(EntityOrientation orientation)
    {
        if (_boss.Status.Orientation != orientation) _boss.SetOrientation(orientation);
    }

    internal void NoteIntroStarted()
    {
        if (_behaviour == null || _behaviour.jumpAttack == null) return;
        _introUntil = Time.time + IntroFixedSeconds + _behaviour.jumpAttack.moveSeconds;
    }

    // ---- Authority: announce ----

    private void Announce(int kind, Vector2 position)
    {
        if (!_isAuthority || IsDead || !EnemySyncManager.IsConnected) return;
        _sequence++;
        EnemyPropSync.Send(_boss, PropSpawned, _sequence * 8 + kind, position);
        SharedDiagnosticLogger.Info($"[BossSync] Sent kind={kind} sequence={_sequence} position={position}");
    }

    internal void NoteActionLaunched(ElderBrotherBehaviour.ELDER_BROTHER_ATTACKS attack)
    {
        if (IsDead) return;
        if (attack == ElderBrotherBehaviour.ELDER_BROTHER_ATTACKS.JUMP)
            Announce(JumpWindUp, _boss.transform.position);
        else if (attack == ElderBrotherBehaviour.ELDER_BROTHER_ATTACKS.AREA)
            // LaunchAction has already turned the boss to its target.
            Announce(_boss.Status.Orientation == EntityOrientation.Right ? SmashWindUpRight : SmashWindUpLeft,
                _boss.transform.position);
    }

    internal void NoteJumpStarted(Vector3 target)
    {
        // The intro jump is played by each client's own scene script.
        if (Time.time >= _introUntil) Announce(JumpLaunch, target);
    }

    internal void NoteSmash()
    {
        Announce(_boss.Status.Orientation == EntityOrientation.Right ? SmashRight : SmashLeft, _boss.transform.position);
    }

    // ---- Follower: replay ----

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName)
    {
        if (op != PropSpawned || _isAuthority || IsDead) return;
        int kind = index & 7;
        SharedDiagnosticLogger.Info($"[BossSync] Replaying kind={kind} position={position} from {sourcePlayerName}");
        // The room's own intro has not finished on this copy: the authority's fight takes over.
        if (Time.time < _introUntil) CutIntro();
        Vector3 here = new Vector3(position.x, position.y, _boss.transform.position.z);
        switch (kind)
        {
            case JumpWindUp:
                StopJumpReplay();
                _boss.transform.position = here;
                _boss.AnimatorInyector.SetMidAir(true);
                break;
            case JumpLaunch:
                StopJumpReplay();
                _jumpReplay = StartCoroutine(ReplayJump(position));
                break;
            case SmashWindUpRight:
            case SmashWindUpLeft:
                StopJumpReplay();
                _boss.transform.position = here;
                Face(kind == SmashWindUpRight ? EntityOrientation.Right : EntityOrientation.Left);
                _boss.AnimatorInyector.BigSmashPreparation();
                break;
            case SmashRight:
            case SmashLeft:
                _boss.transform.position = here;
                Face(kind == SmashRight ? EntityOrientation.Right : EntityOrientation.Left);
                Smash(kind == SmashRight ? Vector3.right : Vector3.left);
                break;
        }
    }

    // Stops vanilla's intro jump, which would otherwise pull the boss away later, and does what its end does.
    private void CutIntro()
    {
        _introUntil = 0f;
        _behaviour.StopAllCoroutines();
        _behaviour.jumpAttack.StopJump();
        _behaviour.jumpAttack.StopAllCoroutines();
        _boss.AnimatorInyector.SetMidAir(false);
        _behaviour.StartBehaviour();
        StartWaitingPeriod?.Invoke(_behaviour, new object[] { 1f });
    }

    private void Smash(Vector3 direction)
    {
        _boss.AnimatorInyector.Smash();
        _behaviour.areaAttack.SummonAreas(direction);
        _behaviour.maceImpact.SummonAreas(direction);
        Core.Logic.CameraManager.ShockwaveManager.Shockwave(_boss.transform.position + direction * 1.5f, 0.4f, 0.3f, 1.4f);
    }

    private System.Collections.IEnumerator ReplayJump(Vector2 target)
    {
        float duration = _behaviour.jumpAttack.moveSeconds;
        _jumpUntil = Time.time + duration + 0.15f;
        _boss.AnimatorInyector.SetMidAir(true);
        _behaviour.jumpAttack.Use(_boss.transform, target);
        yield return new WaitForSeconds(duration * 0.9f);
        _boss.AnimatorInyector.SetMidAir(false);
        Face(target.x >= _boss.transform.position.x ? EntityOrientation.Right : EntityOrientation.Left);
        _jumpReplay = null;
    }

    private void StopJumpReplay()
    {
        if (_jumpReplay == null) return;
        StopCoroutine(_jumpReplay);
        _jumpReplay = null;
    }

    // ---- Hits and death ----

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead || _boss.DamageEffect == null) return;
        _boss.DamageEffect.Blink(0f, 0.15f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        if (_boss == null || _behaviour == null || _deathPlayed) return;
        _deathPlayed = true;
        StopJumpReplay();
        _jumpUntil = 0f;
        _introUntil = 0f;
        // OnDeath is what makes the BossFightManager end the fight (life bar, music, scene events).
        if (!_boss.Status.Dead) _boss.KillInstanteneously();
        if (_boss.DamageArea != null && _boss.DamageArea.DamageAreaCollider != null)
            _boss.DamageArea.DamageAreaCollider.enabled = false;
        if (_boss.showBossDeathEffect) Core.Logic.CameraManager.ScreenEffectsManager.ScreenModeBW(1.5f);
        _behaviour.Death();
    }

    /// <summary>Vanilla Damage already played the death on a local killing hit.</summary>
    internal void NoteNativeDeath() => _deathPlayed = true;
}

/// <summary>Only the scene authority starts actions; it announces each one.</summary>
[HarmonyPatch(typeof(ElderBrotherBehaviour), nameof(ElderBrotherBehaviour.LaunchAction))]
internal static class ElderBrotherLaunchActionPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ElderBrotherBehaviour __instance)
    {
        ElderBrotherEnemySyncHandler handler = __instance == null ? null : __instance.GetComponent<ElderBrotherEnemySyncHandler>();
        return handler == null || !handler.IsFollowerCopy;
    }

    [HarmonyPostfix]
    private static void Postfix(ElderBrotherBehaviour __instance, ElderBrotherBehaviour.ELDER_BROTHER_ATTACKS atk)
    {
        ElderBrotherEnemySyncHandler handler = __instance == null ? null : __instance.GetComponent<ElderBrotherEnemySyncHandler>();
        if (handler != null && !handler.IsFollowerCopy) handler.NoteActionLaunched(atk);
    }
}

/// <summary>Vanilla aims the jump at the local Penitent; aim it at the committed player.</summary>
[HarmonyPatch(typeof(ElderBrotherBehaviour), "GetTargetPredictedPos")]
internal static class ElderBrotherJumpTargetPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ElderBrotherBehaviour __instance, ref Vector3 __result)
    {
        if (__instance == null || !EnemySyncManager.IsConnected || Core.Logic.Penitent == null) return true;
        Transform target = __instance.GetTarget();
        // The local player keeps vanilla's velocity lead; a remote player has no velocity here.
        if (target == null || target == Core.Logic.Penitent.transform) return true;
        __result = target.position;
        return false;
    }
}

[HarmonyPatch(typeof(ElderBrotherBehaviour), nameof(ElderBrotherBehaviour.IntroJump))]
internal static class ElderBrotherIntroPatch
{
    [HarmonyPrefix]
    private static void Prefix(ElderBrotherBehaviour __instance)
    {
        if (__instance == null) return;
        ElderBrotherEnemySyncHandler handler = __instance.GetComponent<ElderBrotherEnemySyncHandler>();
        if (handler != null) handler.NoteIntroStarted();
    }
}

/// <summary>Other bosses share BossJumpAttack; only the Warden has this handler.</summary>
[HarmonyPatch(typeof(BossJumpAttack), nameof(BossJumpAttack.Use))]
internal static class ElderBrotherJumpPatch
{
    [HarmonyPrefix]
    private static void Prefix(Transform parentToMove, Vector3 targetPoint)
    {
        if (parentToMove == null || !EnemySyncManager.IsConnected) return;
        ElderBrotherEnemySyncHandler handler = parentToMove.GetComponent<ElderBrotherEnemySyncHandler>();
        if (handler != null) handler.NoteJumpStarted(targetPoint);
    }
}

[HarmonyPatch(typeof(ElderBrotherAnimatorInyector), nameof(ElderBrotherAnimatorInyector.Smash))]
internal static class ElderBrotherSmashPatch
{
    [HarmonyPostfix]
    private static void Postfix(ElderBrotherAnimatorInyector __instance)
    {
        if (__instance == null || !EnemySyncManager.IsConnected) return;
        ElderBrotherEnemySyncHandler handler = __instance.GetComponentInParent<ElderBrotherEnemySyncHandler>();
        if (handler != null) handler.NoteSmash();
    }
}

/// <summary>A local killing hit runs vanilla Damage, which plays the death itself.</summary>
[HarmonyPatch(typeof(ElderBrother), nameof(ElderBrother.Damage), new[] { typeof(Hit) })]
internal static class ElderBrotherNativeDeathPatch
{
    [HarmonyPostfix]
    private static void Postfix(ElderBrother __instance)
    {
        if (__instance == null || !__instance.Status.Dead) return;
        ElderBrotherEnemySyncHandler handler = __instance.GetComponent<ElderBrotherEnemySyncHandler>();
        if (handler != null) handler.NoteNativeDeath();
    }
}
