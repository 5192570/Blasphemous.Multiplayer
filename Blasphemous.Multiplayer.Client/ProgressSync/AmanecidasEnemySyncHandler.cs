using System;
using System.Collections.Generic;
using System.Reflection;
using DG.Tweening;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Bosses.Amanecidas;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using Maikel.StatelessFSM;
using Plugins.Maikel.StateMachine;
using UnityEngine;
using Attack = Gameplay.GameControllers.Bosses.Amanecidas.AmanecidasBehaviour.AMANECIDA_ATTACKS;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the four Amanecidas and Laudes (<see cref="Amanecidas"/>), on the shared
/// attack replay (<see cref="BossAutomaticReplayHandler"/>).
///
/// Between attacks she floats, and followers take her place from the host. Her shield has its own life: like the
/// Last Son's sword, every client reports the damage it did and every copy subtracts it. A dodge and
/// a parry are seen by one client only and are sent as reactions. The part of the fight she is in
/// (for Laudes: which weapon comes next) is sent with every attack.
/// </summary>
public sealed class AmanecidasEnemySyncHandler : BossAutomaticReplayHandler
{
    private const int ReactionShieldHit = 1;
    private const int ReactionParried = 2;
    private const int ReactionDodged = 3;
    private const int ReactionFightPart = 4;
    private const int FirstCombo = 100;

    // Private vanilla members, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, StateMachine<AmanecidasBehaviour>> States =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, StateMachine<AmanecidasBehaviour>>("_fsm");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, State<AmanecidasBehaviour>> Floating =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, State<AmanecidasBehaviour>>("stFloating");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, Attack> LastAttack =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, Attack>("lastAttack");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, Attack> AttackBefore =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, Attack>("attackBeforeLastAttack");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, int> ActionsBeforeRecharge =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, int>("actionsBeforeShieldRecharge");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, float> DodgeCooldown =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, float>("dodgeCooldown");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, List<AmanecidasBehaviour.AmanecidasFightParameters>> FightParts =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, List<AmanecidasBehaviour.AmanecidasFightParameters>>("currentFightParameterList");
        internal static readonly AccessTools.FieldRef<AmanecidasBehaviour, AmanecidasBehaviour.AmanecidasFightParameters> FightPart =
            AccessTools.FieldRefAccess<AmanecidasBehaviour, AmanecidasBehaviour.AmanecidasFightParameters>("currentFightParameters");
        internal static readonly MethodInfo Launch = AccessTools.Method(typeof(AmanecidasBehaviour), "LaunchAction");
        internal static readonly MethodInfo Wait = AccessTools.Method(typeof(AmanecidasBehaviour), "WaitBetweenActions");
        internal static readonly MethodInfo StopAction = AccessTools.Method(typeof(AmanecidasBehaviour), "StopCurrentAction");
        internal static readonly MethodInfo LookAtPenitent = AccessTools.Method(typeof(AmanecidasBehaviour), "LookAtPenitent");
        internal static readonly MethodInfo WaitAfterParry = AccessTools.Method(typeof(AmanecidasBehaviour), "WaitAfterParry");
    }

    private Amanecidas _boss;
    private AmanecidasBehaviour _behaviour;
    private float _lifeSeen;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Amanecidas;
        if (_boss != null) _behaviour = _boss.GetComponent<AmanecidasBehaviour>();
        _lifeSeen = float.MaxValue;
    }

    protected override bool IsIdle
    {
        get
        {
            StateMachine<AmanecidasBehaviour> states = Fields.States(_behaviour);
            return states != null && states.IsInState(Fields.Floating(_behaviour));
        }
    }

    // Answers to a player: a dodged hit, and a broken shield while Laudes uses her bow.
    protected override bool Interrupts(int kind) =>
        kind == (int)Attack.FALCATA_CounterAttack || kind == (int)Attack.COMMON_MoveBattleBounds;

    protected override void LaunchVanilla(int kind)
    {
        Fields.Launch.Invoke(_behaviour, new object[] { (Attack)kind });
        // What vanilla notes where it picks the attack, which a follower never does.
        if (kind == (int)Attack.FALCATA_CounterAttack) return;
        Fields.AttackBefore(_behaviour) = Fields.LastAttack(_behaviour);
        Fields.LastAttack(_behaviour) = (Attack)kind;
        if (_boss.shieldCurrentHP <= 0f && !IsCommon((Attack)kind)) Fields.ActionsBeforeRecharge(_behaviour)--;
    }

    private static bool IsCommon(Attack attack) => (int)attack < FirstCombo && attack.ToString().StartsWith("COMMON", StringComparison.Ordinal);

    protected override void RestartWait() => Fields.Wait.Invoke(_behaviour, null);

    // ---- Hits ----

    protected override void Flash() => _boss.DamageFlash();

    // Her reaction needs the damage: enough of it stops her while she renews the shield.
    protected override void ReactToHit()
    {
        float life = _boss.Stats.Life.Current;
        _behaviour.Damage(new Hit { DamageAmount = Mathf.Max(0f, Mathf.Min(_lifeSeen, _boss.Stats.Life.CurrentMax) - life) });
        _lifeSeen = life;
    }

    internal void NoteLocalDamage(float shieldBefore)
    {
        _lifeSeen = _boss.Stats.Life.Current;
        float damage = shieldBefore - _boss.shieldCurrentHP;
        if (damage > 0f) SendReaction(ReactionShieldHit, new Vector2(damage, 0f));
    }

    protected override void PlayDeath()
    {
        _boss.shield.Death();
        _behaviour.Death();
    }

    // ---- Reactions ----

    protected override void OnAnnounced(int kind)
    {
        List<AmanecidasBehaviour.AmanecidasFightParameters> parts = Fields.FightParts(_behaviour);
        int part = parts == null ? -1 : parts.IndexOf(Fields.FightPart(_behaviour));
        if (part >= 0) SendReaction(ReactionFightPart, new Vector2(part, 0f));
    }

    internal void NoteLocalParry() => SendReaction(ReactionParried, _boss.transform.position);

    /// <summary>The local player's hit was dodged while another player runs the fight.</summary>
    internal bool DodgeAsFollower()
    {
        if (!_behaviour.IsDodging() || Fields.LastAttack(_behaviour) == Attack.COMMON_ChangeWeapon) return false;
        Fields.DodgeCooldown(_behaviour) = _behaviour.dodgeMaxCooldown;
        SendReaction(ReactionDodged, _boss.transform.position);
        return true;
    }

    protected override void ApplyReaction(int reaction, Vector2 data, string playerName)
    {
        switch (reaction)
        {
            case ReactionShieldHit: ApplyShieldHit(data.x); break;
            case ReactionParried: ShowParry(); break;
            // Does nothing unless she can dodge here too.
            case ReactionDodged: if (IsAuthorityCopy) _behaviour.DodgeHit(default(Hit)); break;
            case ReactionFightPart: if (IsFollowerCopy) ApplyFightPart((int)data.x); break;
        }
    }

    // The steps of Amanecidas.TakeShieldDamage without the hit pause.
    private void ApplyShieldHit(float damage)
    {
        if (_boss.shieldCurrentHP <= 0f) return;
        if (_boss.shieldCurrentHP <= damage)
        {
            _boss.ForceBreakShield();
            return;
        }
        if (!_boss.AnimatorInyector.IsOut()) _boss.shield.FlashShieldFromPenitent();
        float left = _boss.shieldCurrentHP / _boss.shieldMaxHP;
        _boss.shield.SetDamagePercentage(left);
        _boss.shieldCurrentHP -= damage;
        _boss.Audio.PlayShield_AUDIO(left);
    }

    // The steps of AmanecidasBehaviour.Parry.
    private void ShowParry()
    {
        StopWaiting();
        Fields.StopAction.Invoke(_behaviour, null);
        Fields.LookAtPenitent.Invoke(_behaviour, new object[] { true });
        _behaviour.SetGhostTrail(false);
        _behaviour.transform.DOKill(true);
        _boss.AnimatorInyector.Parry();
        _behaviour.SetInterruptable(true);
        Fields.WaitAfterParry.Invoke(_behaviour, null);
    }

    private void ApplyFightPart(int part)
    {
        List<AmanecidasBehaviour.AmanecidasFightParameters> parts = Fields.FightParts(_behaviour);
        if (parts != null && part >= 0 && part < parts.Count) Fields.FightPart(_behaviour) = parts[part];
    }
}

[HarmonyPatch(typeof(AmanecidasBehaviour), "LaunchAction")]
internal static class AmanecidasLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AmanecidasBehaviour __instance, Attack action)
    {
        // The intro belongs to the room, her death to the shared death path.
        if (action == Attack.COMMON_Intro || action == Attack.COMMON_Death) return true;
        AmanecidasEnemySyncHandler handler = __instance.GetComponent<AmanecidasEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)action);
    }
}

/// <summary>Laudes moves the arena when her shield breaks; the authority announces that move.</summary>
[HarmonyPatch(typeof(AmanecidasBehaviour), nameof(AmanecidasBehaviour.MoveBattleBoundsIfNeeded))]
internal static class AmanecidasMoveArenaPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AmanecidasBehaviour __instance, ref bool __result)
    {
        AmanecidasEnemySyncHandler handler = __instance.GetComponent<AmanecidasEnemySyncHandler>();
        if (handler == null || !handler.IsFollowerCopy) return true;
        __result = false;
        return false;
    }
}

[HarmonyPatch(typeof(AmanecidasBehaviour), nameof(AmanecidasBehaviour.DodgeHit))]
internal static class AmanecidasDodgePatch
{
    [HarmonyPrefix]
    private static bool Prefix(AmanecidasBehaviour __instance, ref bool __result)
    {
        AmanecidasEnemySyncHandler handler = __instance.GetComponent<AmanecidasEnemySyncHandler>();
        if (handler == null || !handler.IsFollowerCopy) return true;
        __result = handler.DodgeAsFollower();
        return false;
    }
}

[HarmonyPatch(typeof(AmanecidasBehaviour), nameof(AmanecidasBehaviour.Parry))]
internal static class AmanecidasParryPatch
{
    [HarmonyPostfix]
    private static void Postfix(AmanecidasBehaviour __instance)
    {
        AmanecidasEnemySyncHandler handler = __instance.GetComponent<AmanecidasEnemySyncHandler>();
        if (handler != null) handler.NoteLocalParry();
    }
}

[HarmonyPatch(typeof(Amanecidas), nameof(Amanecidas.Damage))]
internal static class AmanecidasDamagePatch
{
    [HarmonyPrefix]
    private static void Prefix(Amanecidas __instance, out float __state) => __state = __instance.shieldCurrentHP;

    [HarmonyPostfix]
    private static void Postfix(Amanecidas __instance, float __state)
    {
        AmanecidasEnemySyncHandler handler = __instance.GetComponent<AmanecidasEnemySyncHandler>();
        if (handler != null) handler.NoteLocalDamage(__state);
    }
}
