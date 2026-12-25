using System;
using System.Collections.Generic;
using Gameplay.GameControllers.Bosses.ElderBrother;
using Gameplay.GameControllers.Bosses.PietyMonster;
using Gameplay.GameControllers.Entities;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Sync identities for bosses. A boss is one object placed in its own arena, so its class names it
/// (<c>BOSS|ElderBrother</c>) on every client without a spawn point. One row per synced boss.
/// Where one class covers several fights, the fight is named too (<c>BOSS|Amanecidas:BOW</c>).
/// </summary>
internal static class BossSyncIdentity
{
    private const string IdPrefix = "BOSS|";

    private static readonly Type[] BossTypes =
    {
        typeof(ElderBrother), // Warden of the Silent Sorrow
        typeof(PietyMonster), // Ten Piedad
        typeof(Gameplay.GameControllers.Bosses.TresAngustias.TresAngustiasMaster), // Tres Angustias
        typeof(Gameplay.GameControllers.Bosses.BurntFace.BurntFace), // Our Lady of the Charred Visage
        typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua.Perpetua), // Perpetva
        typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Esdras.Esdras), // Esdras
        typeof(Gameplay.GameControllers.Bosses.BejeweledSaint.BejeweledSaintHead), // Melquiades
        typeof(Gameplay.GameControllers.Bosses.BlindBaby.WickerWurm), // Exposito
        typeof(Gameplay.GameControllers.Bosses.Quirce.Quirce), // Quirce
        typeof(Gameplay.GameControllers.Bosses.Crisanta.Crisanta), // Crisanta
        typeof(Gameplay.GameControllers.Bosses.PontiffOldman.PontiffOldman), // Escribar
        typeof(Gameplay.GameControllers.Bosses.PontiffGiant.PontiffGiant), // Last Son of the Miracle
        typeof(Gameplay.GameControllers.Bosses.Amanecidas.Amanecidas), // Amanecidas and Laudes
        typeof(Gameplay.GameControllers.Bosses.Isidora.Isidora), // Isidora
        typeof(Gameplay.GameControllers.Bosses.Snake.Snake), // Sierpes
    };

    private static readonly Dictionary<string, Enemy> Found = new();

    internal static bool IsBossId(string id) => id != null && id.StartsWith(IdPrefix, StringComparison.Ordinal);

    internal static bool TryGetId(Enemy enemy, out string id)
    {
        id = null;
        if (enemy == null) return false;
        foreach (Type type in BossTypes)
        {
            if (!type.IsInstanceOfType(enemy)) continue;
            id = IdOf(type, enemy);
            return true;
        }
        return false;
    }

    private static string IdOf(Type type, Enemy enemy)
    {
        string fight = FightOf(enemy);
        return IdPrefix + type.Name + (fight == null ? string.Empty : ":" + fight);
    }

    private static string FightOf(Enemy enemy)
    {
        // Her room holds her twice.
        if (enemy is Gameplay.GameControllers.Bosses.Crisanta.Crisanta crisanta)
            return crisanta.IsCrisantaRedux ? "Second" : null;
        // One class for all four and Laudes. Only Laudes changes weapon during the fight.
        if (enemy is Gameplay.GameControllers.Bosses.Amanecidas.Amanecidas amanecida)
            return amanecida.IsLaudes ? "Laudes" : amanecida.GetComponent<Gameplay.GameControllers.Bosses.Amanecidas.AmanecidasBehaviour>().currentWeapon.ToString();
        return null;
    }

    /// <summary>The boss in the loaded scene; false while it is absent or inactive.</summary>
    internal static bool TryGetEnemy(string id, out Enemy enemy)
    {
        enemy = null;
        string typeName = id.Substring(IdPrefix.Length).Split(':')[0];
        foreach (Type type in BossTypes)
        {
            if (typeName != type.Name) continue;
            // Unity's == also catches a cached boss of an unloaded scene.
            if (!Found.TryGetValue(id, out enemy) || enemy == null)
            {
                enemy = null;
                foreach (UnityEngine.Object found in UnityEngine.Object.FindObjectsOfType(type))
                    if (found is Enemy candidate && IdOf(type, candidate) == id) enemy = candidate;
                Found[id] = enemy;
            }
            return enemy != null;
        }
        return false;
    }
}
