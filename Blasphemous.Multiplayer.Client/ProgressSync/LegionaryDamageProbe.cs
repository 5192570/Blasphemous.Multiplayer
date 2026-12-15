using Blasphemous.ModdingAPI;
using Gameplay.GameControllers.Enemies.Legionary;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Temporary read-only probe: one log line per hit on a Legionary, showing why vanilla
/// Legionary.Damage did or did not apply it. Vanilla only applies a hit when it is not
/// guarded (IsGuarding, front guard) and CanTakeDamage is true; CanTakeDamage is opened by
/// Parry() and the AnimationEvent_OpenToAttacks clip event and closed again by
/// AnimationEvent_CloseAttackWindow or after the first post-parry hit. The clip events are
/// not visible in the prefab export, so this answers "why did the riposte do nothing" from
/// the game itself. Changes nothing. Remove once the Legionary question is settled.
/// </summary>
[HarmonyPatch(typeof(Legionary), nameof(Legionary.Damage))]
internal static class LegionaryDamageProbe
{
    [HarmonyPrefix]
    private static void Prefix(Legionary __instance, Hit hit, out string __state)
    {
        __state = null;
        if (__instance == null) return;
        bool guarded = __instance.IsHitGuarded(hit);
        bool gotParry = __instance.Behaviour != null && __instance.Behaviour.GotParry;
        __state = $"canTakeDamage={__instance.CanTakeDamage}, isGuarding={__instance.IsGuarding}, hitGuarded={guarded}, gotParry={gotParry}, " +
                  $"damageType={hit.DamageType}, amount={hit.DamageAmount:0.#}, side={(hit.AttackingEntity != null && hit.AttackingEntity.transform.position.x < __instance.transform.position.x ? "left" : "right")}, " +
                  $"facing={__instance.Status.Orientation}, lifeBefore={__instance.Stats.Life.Current:0.#}";
    }

    [HarmonyPostfix]
    private static void Postfix(Legionary __instance, string __state)
    {
        if (__instance == null || __state == null) return;
        ModLog.Info($"[LegionaryProbe] {__state}, lifeAfter={__instance.Stats.Life.Current:0.#}, canTakeDamageAfter={__instance.CanTakeDamage}");
    }
}
