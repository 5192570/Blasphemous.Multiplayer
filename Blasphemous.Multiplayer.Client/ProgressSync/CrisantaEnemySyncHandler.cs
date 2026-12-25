using System.Collections.Generic;
using System.Reflection;
using DG.Tweening;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.Crisanta;
using Gameplay.GameControllers.Bosses.Generic.Attacks;
using Gameplay.GameControllers.Bosses.Quirce.Attack;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Crisanta of the Wrapped Agony (<see cref="Crisanta"/>), on the shared attack
/// replay (<see cref="BossReplayHandler"/>). Both of her fights use it; <see cref="BossSyncIdentity"/>
/// tells them apart.
///
/// Combos are queued by vanilla on every copy, and each step is announced like any other attack.
/// A parry and a hit on her guard are seen by one client only and are sent as reactions. The parry is
/// shown on the other copies without calling the native Parry (hard rule); a guard hit is answered by
/// the authority, whose counter attack then arrives as an announced attack.
///
/// Whether the second fight happens depends on the True Heart in the player's sword. In co-op the
/// scene authority's sword decides for everyone, or the players would end up in different fights.
/// </summary>
public sealed class CrisantaEnemySyncHandler : BossReplayHandler
{
    private const int ReactionParried = 1;
    private const int ReactionParriedInAir = 2;
    private const int ReactionGuardHit = 3;
    private const int ReactionTrueHeart = 4;

    // Private vanilla members, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, List<CrisantaBehaviour.Crisanta_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<CrisantaBehaviour, List<CrisantaBehaviour.Crisanta_ATTACKS>>("queuedActions");
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, bool> JustParried =
            AccessTools.FieldRefAccess<CrisantaBehaviour, bool>("justParried");
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, float> AfterParryWait =
            AccessTools.FieldRefAccess<CrisantaBehaviour, float>("afterParryWaitTime");
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, float> BackDuration =
            AccessTools.FieldRefAccess<CrisantaBehaviour, float>("backDisplDurationFactor");
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, float> BackLength =
            AccessTools.FieldRefAccess<CrisantaBehaviour, float>("backDisplLengthFactor");
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, BossAreaSummonAttack> DramaLightning =
            AccessTools.FieldRefAccess<CrisantaBehaviour, BossAreaSummonAttack>("dramaLightningAttack");
        internal static readonly AccessTools.FieldRef<CrisantaBehaviour, BossAreaSummonAttack> Lightning =
            AccessTools.FieldRefAccess<CrisantaBehaviour, BossAreaSummonAttack>("lightningAttack");
        internal static readonly MethodInfo Wait = AccessTools.Method(typeof(CrisantaBehaviour), "StartWaitingPeriod");
        internal static readonly MethodInfo CancelAttacks = AccessTools.Method(typeof(CrisantaBehaviour), "CancelAttacks");
        internal static readonly MethodInfo CancelCombo = AccessTools.Method(typeof(CrisantaBehaviour), "CancelCombo");
        internal static readonly MethodInfo Backflip = AccessTools.Method(typeof(CrisantaBehaviour), "IssueBackflip");
    }

    // The authority's answer for this scene; null until its first attack arrives.
    private static bool? _trueHeart;
    private static string _trueHeartScene;

    private Crisanta _boss;
    private CrisantaBehaviour _behaviour;
    private bool _introRefused;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Crisanta;
        if (_boss == null) return;
        _behaviour = _boss.GetComponent<CrisantaBehaviour>();
        if (!_boss.IsCrisantaRedux) _trueHeart = null;
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;
    // The second fight's intro ends in an attack instead of a free moment.
    protected override bool IntroPlayed => _introRefused || base.IntroPlayed;

    protected override bool Interrupts(int kind) => kind == (int)CrisantaBehaviour.Crisanta_ATTACKS.COUNTER_BLINK;

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        if (Interrupts(kind))
        {
            _behaviour.StopAllCoroutines();
            _behaviour.transform.DOKill(true);
            Fields.CancelCombo.Invoke(_behaviour, null);
        }
        base.PrepareReplay(kind, data);
        Unqueue(Fields.Queue(_behaviour), (CrisantaBehaviour.Crisanta_ATTACKS)kind);
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((CrisantaBehaviour.Crisanta_ATTACKS)kind);

    /// <summary>A follower's own copy wanted to attack; it now waits for the authority's attack.</summary>
    internal void NoteRefused()
    {
        _introRefused = true;
        _behaviour.currentState = BOSS_STATES.WAITING;
    }

    protected override void Flash() => _boss.DamageFlash();

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() => _behaviour.Death();

    // ---- True Heart ----

    protected override void OnAnnounced(int kind)
    {
        bool equipped = Core.InventoryManager.IsTrueSwordHeartEquiped();
        SetTrueHeart(equipped);
        SendReaction(ReactionTrueHeart, new Vector2(equipped ? 1f : 0f, 0f));
    }

    private static void SetTrueHeart(bool equipped)
    {
        _trueHeart = equipped;
        _trueHeartScene = Core.LevelManager.currentLevel.LevelName;
    }

    internal static bool TryGetTrueHeart(out bool equipped)
    {
        equipped = _trueHeart == true;
        return _trueHeart != null && EnemySyncManager.IsConnected && Core.LevelManager.currentLevel != null &&
            Core.LevelManager.currentLevel.LevelName == _trueHeartScene;
    }

    // ---- Parry and guard ----

    internal bool IsInAir => _boss.Controller.PlatformCharacterPhysics.GravityScale == 0f;

    internal void NoteLocalParry(bool inAir) => SendReaction(inAir ? ReactionParriedInAir : ReactionParried, _boss.transform.position);

    /// <summary>The local player hit her guard while another player runs the fight.</summary>
    internal void NoteLocalGuardHit()
    {
        Core.Logic.ScreenFreeze.Freeze(0.05f, 0.2f);
        _boss.Audio.PlayParry_AUDIO();
        SendReaction(ReactionGuardHit, _boss.transform.position);
    }

    protected override void ApplyReaction(int reaction, Vector2 data, string playerName)
    {
        switch (reaction)
        {
            case ReactionParried: ShowParry(false); break;
            case ReactionParriedInAir: ShowParry(true); break;
            // Does nothing unless she still guards here.
            case ReactionGuardHit: if (IsAuthorityCopy) _behaviour.OnGuardHit(); break;
            case ReactionTrueHeart: if (IsFollowerCopy) SetTrueHeart(data.x > 0.5f); break;
        }
    }

    // The steps of CrisantaBehaviour.Parry.
    private void ShowParry(bool inAir)
    {
        _behaviour.transform.rotation = Quaternion.identity;
        _boss.Controller.SmartPlatformCollider.EnableCollision2D = true;
        _boss.Controller.PlatformCharacterPhysics.GravityScale = 1f;
        _boss.DamageByContact = true;
        Fields.CancelAttacks.Invoke(_behaviour, null);
        Fields.CancelCombo.Invoke(_behaviour, null);
        _behaviour.StopAllCoroutines();
        _behaviour.SetGhostTrail(false);
        _behaviour.transform.DOKill();
        if (inAir)
        {
            Fields.Backflip.Invoke(_behaviour, null);
            return;
        }
        _boss.AnimatorInyector.Parry();
        if (_boss.IsCrisantaRedux)
        {
            Vector3 position = _behaviour.transform.position;
            position.x = (position.x + BossAim.PositionOf(Core.Logic.Penitent, Channel).x) / 2f;
            Fields.DramaLightning(_behaviour).SummonAreaOnPoint(position);
            Fields.Lightning(_behaviour).SummonAreaOnPoint(position);
        }
        _behaviour.BackDisplacement(Fields.BackDuration(_behaviour), Fields.BackLength(_behaviour));
        _behaviour.SetRecovering(true);
        Fields.JustParried(_behaviour) = true;
        Fields.Wait.Invoke(_behaviour, new object[] { Fields.AfterParryWait(_behaviour) });
    }
}

[HarmonyPatch(typeof(CrisantaBehaviour), nameof(CrisantaBehaviour.LaunchAction))]
internal static class CrisantaLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CrisantaBehaviour __instance, CrisantaBehaviour.Crisanta_ATTACKS atk)
    {
        // Her death is an "attack" too; it comes from the shared death path.
        if (atk == CrisantaBehaviour.Crisanta_ATTACKS.DEATH) return true;
        CrisantaEnemySyncHandler handler = __instance.GetComponent<CrisantaEnemySyncHandler>();
        if (handler == null || handler.AllowLaunch((int)atk)) return true;
        handler.NoteRefused();
        return false;
    }
}

[HarmonyPatch(typeof(CrisantaBehaviour), nameof(CrisantaBehaviour.Parry))]
internal static class CrisantaParryPatch
{
    [HarmonyPrefix]
    private static void Prefix(CrisantaBehaviour __instance, out bool __state)
    {
        CrisantaEnemySyncHandler handler = __instance.GetComponent<CrisantaEnemySyncHandler>();
        __state = handler != null && handler.IsInAir;
    }

    [HarmonyPostfix]
    private static void Postfix(CrisantaBehaviour __instance, bool __state)
    {
        CrisantaEnemySyncHandler handler = __instance.GetComponent<CrisantaEnemySyncHandler>();
        if (handler != null) handler.NoteLocalParry(__state);
    }
}

[HarmonyPatch(typeof(CrisantaBehaviour), nameof(CrisantaBehaviour.OnGuardHit))]
internal static class CrisantaGuardHitPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CrisantaBehaviour __instance)
    {
        CrisantaEnemySyncHandler handler = __instance.GetComponent<CrisantaEnemySyncHandler>();
        if (handler == null || !handler.IsFollowerCopy) return true;
        handler.NoteLocalGuardHit();
        return false;
    }
}

/// <summary>In her room every client uses the scene authority's sword (see the handler).</summary>
[HarmonyPatch(typeof(InventoryManager), nameof(InventoryManager.IsTrueSwordHeartEquiped))]
internal static class CrisantaTrueHeartPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref bool __result)
    {
        if (CrisantaEnemySyncHandler.TryGetTrueHeart(out bool equipped)) __result = equipped;
    }
}
