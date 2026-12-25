using System.Collections.Generic;
using System.Reflection;
using Gameplay.GameControllers.Bosses.PontiffGiant;
using Gameplay.GameControllers.Bosses.PontiffSword;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the Last Son of the Miracle (<see cref="PontiffGiant"/>), on the shared
/// attack replay (<see cref="BossReplayHandler"/>).
///
/// He stands still, so each attack carries the place of his sword instead of his own. The sword has
/// its own life and comes back after a while. It is not a synced enemy: every client counts its own
/// hits on it and reports the damage, and since every copy subtracts the same hits, it breaks
/// everywhere. The platforms run on a clock; the authority sends that clock with each attack.
/// </summary>
public sealed class PontiffGiantEnemySyncHandler : BossReplayHandler
{
    private const int ReactionSwordHit = 1;
    private const int ReactionSwordGuarded = 2;
    private const int ReactionPlatforms = 3;
    private const float PlatformTolerance = 0.25f;

    // Private vanilla members, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<PontiffGiantBehaviour, List<PontiffGiantBehaviour.PontiffGiant_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<PontiffGiantBehaviour, List<PontiffGiantBehaviour.PontiffGiant_ATTACKS>>("queuedActions");
        internal static readonly AccessTools.FieldRef<PontiffGiantBehaviour, PontiffSwordBehaviour> Sword =
            AccessTools.FieldRefAccess<PontiffGiantBehaviour, PontiffSwordBehaviour>("sword");
        internal static readonly AccessTools.FieldRef<PontiffGiantBehaviour, float> RevivalCounter =
            AccessTools.FieldRefAccess<PontiffGiantBehaviour, float>("_swordRevivalCounter");
        internal static readonly MethodInfo SwordGuarded = AccessTools.Method(typeof(PontiffSwordBehaviour), "OnMeleeAttackGuarded");
    }

    private static PontiffGiantEnemySyncHandler _current;

    private PontiffGiant _boss;
    private PontiffGiantBehaviour _behaviour;
    private PontiffSwordBehaviour _sword;
    private bool _mirroringGuard;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as PontiffGiant;
        if (_boss == null) return;
        _behaviour = _boss.GetComponent<PontiffGiantBehaviour>();
        _sword = Fields.Sword(_behaviour);
        _current = this;
    }

    /// <summary>The handler of the fight this sword belongs to, or null.</summary>
    internal static PontiffGiantEnemySyncHandler Of(PontiffSwordBehaviour sword) =>
        _current != null && _current._sword == sword ? _current : null;

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;
    // The fire and beam attacks last longer than the usual five seconds.
    protected override float ForceAfter => 10f;

    protected override Vector2 AttackData => _sword.transform.position;

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        Transform sword = _sword.transform;
        if (_sword.currentSwordState != SWORD_STATES.DESTROYED)
            sword.position = new Vector3(data.x, data.y, sword.position.z);
        PontiffGiantBehaviour.PontiffGiant_ATTACKS attack = (PontiffGiantBehaviour.PontiffGiant_ATTACKS)kind;
        Unqueue(Fields.Queue(_behaviour), attack);
        // Vanilla clears this where it picks the attack, which a follower never does.
        if (attack == PontiffGiantBehaviour.PontiffGiant_ATTACKS.REVIVE_SWORD) Fields.RevivalCounter(_behaviour) = 0f;
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((PontiffGiantBehaviour.PontiffGiant_ATTACKS)kind);

    protected override void Flash() => _boss.DamageFlash();

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() => _behaviour.Death();

    protected override void OnAnnounced(int kind)
    {
        if (_behaviour.ashPlatformManager.activated)
            SendReaction(ReactionPlatforms, new Vector2(_behaviour.ashPlatformManager.currentIndex, _behaviour.ashPlatformManager.currentCounter));
    }

    // ---- Sword ----

    internal void NoteLocalSwordHit(float damage) => SendReaction(ReactionSwordHit, new Vector2(damage, 0f));

    internal void NoteLocalSwordGuarded()
    {
        if (!_mirroringGuard) SendReaction(ReactionSwordGuarded, _sword.transform.position);
    }

    protected override void ApplyReaction(int reaction, Vector2 data, string playerName)
    {
        switch (reaction)
        {
            case ReactionSwordHit: ApplySwordHit(data.x); break;
            case ReactionSwordGuarded: ApplySwordGuarded(); break;
            case ReactionPlatforms: if (IsFollowerCopy) ApplyPlatforms((int)data.x, data.y); break;
        }
    }

    // The steps of PontiffSword.Damage, without the damage calculation: the hitting client did that.
    private void ApplySwordHit(float damage)
    {
        PontiffSword sword = _sword.PontiffSword;
        if (sword == null || sword.Status.Dead) return;
        sword.DamageFlash();
        if (sword.Stats.Life.Current > damage)
        {
            sword.Stats.Life.Current -= damage;
            _sword.Damage();
            return;
        }
        sword.KillInstanteneously();
        if (sword.DamageArea != null) sword.DamageArea.DamageAreaCollider.enabled = false;
        _sword.Death();
    }

    private void ApplySwordGuarded()
    {
        // Only a slash that is still running here can bounce.
        if (!_sword.meleeAttack.damageOnEnterArea) return;
        _mirroringGuard = true;
        try { Fields.SwordGuarded.Invoke(_sword, null); }
        finally { _mirroringGuard = false; }
    }

    private void ApplyPlatforms(int index, float counter)
    {
        Gameplay.GameControllers.Environment.AshPlatformFightManager platforms = _behaviour.ashPlatformManager;
        if (!platforms.activated) return;
        if (platforms.currentIndex == index && Mathf.Abs(platforms.currentCounter - counter) < PlatformTolerance) return;
        platforms.currentIndex = index;
        platforms.currentCounter = counter;
    }
}

[HarmonyPatch(typeof(PontiffGiantBehaviour), nameof(PontiffGiantBehaviour.LaunchAction))]
internal static class PontiffGiantLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(PontiffGiantBehaviour __instance, PontiffGiantBehaviour.PontiffGiant_ATTACKS atk)
    {
        PontiffGiantEnemySyncHandler handler = __instance.GetComponent<PontiffGiantEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}

[HarmonyPatch(typeof(PontiffSword), nameof(PontiffSword.Damage))]
internal static class PontiffSwordDamagePatch
{
    [HarmonyPrefix]
    private static void Prefix(PontiffSword __instance, out float __state) => __state = __instance.Stats.Life.Current;

    [HarmonyPostfix]
    private static void Postfix(PontiffSword __instance, float __state)
    {
        float damage = __state - __instance.Stats.Life.Current;
        if (damage <= 0f) return;
        PontiffGiantEnemySyncHandler handler = PontiffGiantEnemySyncHandler.Of(__instance.Behaviour);
        if (handler != null) handler.NoteLocalSwordHit(damage);
    }
}

[HarmonyPatch(typeof(PontiffSwordBehaviour), "OnMeleeAttackGuarded")]
internal static class PontiffSwordGuardedPatch
{
    [HarmonyPostfix]
    private static void Postfix(PontiffSwordBehaviour __instance)
    {
        PontiffGiantEnemySyncHandler handler = PontiffGiantEnemySyncHandler.Of(__instance);
        if (handler != null) handler.NoteLocalSwordGuarded();
    }
}
