using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Players;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.PietyMonster;
using Gameplay.GameControllers.Bosses.PietyMonster.Attack;
using Gameplay.GameControllers.Bosses.PietyMonster.ThornProjectile;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Ten Piedad's thorns and the bushes they grow where they land. The authority numbers each throw;
/// every copy throws its own thorn at the same point, and the bush inherits the thorn's number. When
/// a player breaks either one (or is hit by it), the number is announced (PropBroken) and the other
/// copies break theirs. One instance per boss handler.
/// </summary>
internal sealed class PietyThornSync
{
    private readonly PietyMonster _boss;
    private readonly Dictionary<int, ThornProjectile> _thorns = new();
    private readonly Dictionary<int, PietyBush> _bushes = new();
    private int _replaying;

    // The thorn that is landing right now: the bush created in that call takes its number.
    private static PietyThornSync _landingOwner;
    private static int _landingIndex;

    internal PietyThornSync(PietyMonster boss) => _boss = boss;

    /// <summary>Follower: throws the authority's thorn from this copy's mouth.</summary>
    internal void Replay(int index, Vector2 aim)
    {
        PietySpitAttack spit = _boss.PietyBehaviour.SpitAttack;
        if (spit == null || _boss.PietyRootsManager == null || _boss.PietyRootsManager.Collider == null || Core.Logic.Penitent == null) return;
        // Spit takes its aim from this list; the target object itself is not used in flight.
        spit.Target = Core.Logic.Penitent.gameObject;
        spit.HorPositions.Clear();
        spit.HorPositions.Add(aim.x);
        _replaying = index;
        try { spit.Spit(); }
        finally { _replaying = 0; }
    }

    internal void OnThrown(PietyMonsterEnemySyncHandler handler, ThornProjectile thorn, Vector2 aim)
    {
        int index = _replaying != 0 ? _replaying : handler.IsFollowerCopy ? 0 : handler.AnnounceThorn(aim);
        if (index != 0) _thorns[index] = thorn;
    }

    /// <summary>Broken by something on this screen (not by landing).</summary>
    internal void OnThornBroken(ThornProjectile thorn)
    {
        if (TryRemove(_thorns, thorn, out int index)) Send(index, thorn.transform.position);
    }

    internal void OnBushGone(PietyBush bush, bool announce)
    {
        if (TryRemove(_bushes, bush, out int index) && announce) Send(index, bush.transform.position);
    }

    private void Send(int index, Vector2 position) =>
        EnemyPropSync.Send(_boss, EnemySyncHandler.PropBroken, index, position);

    internal void ApplyBroken(int index)
    {
        // Forgotten before it breaks, so the break is not announced back.
        if (_bushes.TryGetValue(index, out PietyBush bush))
        {
            _bushes.Remove(index);
            if (bush != null) bush.DestroyBush();
        }
        if (_thorns.TryGetValue(index, out ThornProjectile thorn))
        {
            _thorns.Remove(index);
            if (thorn != null) thorn.Damage(default(Hit));
        }
    }

    internal void BeginLanding(ThornProjectile thorn)
    {
        if (!TryRemove(_thorns, thorn, out int index)) return;
        _landingOwner = this;
        _landingIndex = index;
    }

    internal static void EndLanding()
    {
        _landingOwner = null;
        _landingIndex = 0;
    }

    internal static void OnBushPlanted(PietyBush bush)
    {
        if (_landingOwner != null) _landingOwner._bushes[_landingIndex] = bush;
    }

    private static bool TryRemove<T>(Dictionary<int, T> items, T item, out int index) where T : Object
    {
        index = 0;
        foreach (KeyValuePair<int, T> pair in items)
        {
            if (!ReferenceEquals(pair.Value, item)) continue;
            index = pair.Key;
            break;
        }
        return index != 0 && items.Remove(index);
    }

    internal static PietyThornSync Of(PietyMonster boss) => PietyMonsterEnemySyncHandler.Of(boss)?.Thorns;
}

[HarmonyPatch(typeof(ThornProjectile), nameof(ThornProjectile.Throw))]
internal static class PietyThornThrowPatch
{
    [HarmonyPostfix]
    private static void Postfix(ThornProjectile __instance, Vector3 target)
    {
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Of(__instance.AttackingEntity as PietyMonster);
        handler?.Thorns?.OnThrown(handler, __instance, target);
    }
}

[HarmonyPatch(typeof(ThornProjectile), "Break")]
internal static class PietyThornBreakPatch
{
    [HarmonyPrefix]
    private static void Prefix(ThornProjectile __instance) =>
        PietyThornSync.Of(__instance.AttackingEntity as PietyMonster)?.OnThornBroken(__instance);
}

[HarmonyPatch(typeof(PietyBushManager), "OnTriggerEnter2D")]
internal static class PietyThornLandingPatch
{
    [HarmonyPrefix]
    private static void Prefix(Collider2D other)
    {
        if (!EnemySyncManager.IsConnected || other == null || !other.CompareTag("NPC")) return;
        ThornProjectile thorn = other.transform.root.GetComponentInChildren<ThornProjectile>();
        if (thorn != null) PietyThornSync.Of(thorn.AttackingEntity as PietyMonster)?.BeginLanding(thorn);
    }

    [HarmonyFinalizer]
    private static void Finalizer() => PietyThornSync.EndLanding();
}

[HarmonyPatch(typeof(PietyBush), nameof(PietyBush.SetOwner))]
internal static class PietyBushPlantedPatch
{
    [HarmonyPostfix]
    private static void Postfix(PietyBush __instance) => PietyThornSync.OnBushPlanted(__instance);
}

[HarmonyPatch(typeof(PietyBush), nameof(PietyBush.DestroyBush))]
internal static class PietyBushDestroyPatch
{
    [HarmonyPrefix]
    private static void Prefix(PietyBush __instance) =>
        PietyThornSync.Of(__instance.Owner)?.OnBushGone(__instance, !PietyBushClearPatch.Clearing);
}

/// <summary>Cut down with the sword: vanilla does not go through DestroyBush.</summary>
[HarmonyPatch(typeof(PietyBush), nameof(PietyBush.Damage))]
internal static class PietyBushCutPatch
{
    [HarmonyPostfix]
    private static void Postfix(PietyBush __instance)
    {
        if (__instance.Life <= 0f) PietyThornSync.Of(__instance.Owner)?.OnBushGone(__instance, true);
    }
}

/// <summary>The boss clears every bush from an animation event, which each copy plays itself.</summary>
[HarmonyPatch(typeof(PietyBushManager), nameof(PietyBushManager.DestroyBushes))]
internal static class PietyBushClearPatch
{
    internal static bool Clearing { get; private set; }

    [HarmonyPrefix]
    private static void Prefix() => Clearing = true;

    [HarmonyFinalizer]
    private static void Finalizer() => Clearing = false;
}

/// <summary>
/// A bush withers when anything on the Enemy layer touches it. Another player's PvP hurtbox is on
/// that layer; their own game decides what the bush does to them.
/// </summary>
[HarmonyPatch(typeof(PietyBush), "OnTriggerEnter2D")]
internal static class PietyBushPuppetPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Collider2D other) =>
        !EnemySyncManager.IsConnected || other == null || other.GetComponentInParent<OtherPlayerScript>() == null;
}
