using System;
using System.Collections.Generic;
using Gameplay.GameControllers.Bosses.ElderBrother;
using Gameplay.GameControllers.Bosses.PietyMonster;
using Gameplay.GameControllers.Entities;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Sync identities for bosses. A boss is one object placed in its own arena, so its class names it
/// (<c>BOSS|ElderBrother</c>) on every client without a spawn point. One row per synced boss.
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
            id = IdPrefix + type.Name;
            return true;
        }
        return false;
    }

    /// <summary>The boss in the loaded scene; false while it is absent or inactive.</summary>
    internal static bool TryGetEnemy(string id, out Enemy enemy)
    {
        enemy = null;
        foreach (Type type in BossTypes)
        {
            if (id != IdPrefix + type.Name) continue;
            // Unity's == also catches a cached boss of an unloaded scene.
            if (!Found.TryGetValue(id, out enemy) || enemy == null)
            {
                enemy = UnityEngine.Object.FindObjectOfType(type) as Enemy;
                Found[id] = enemy;
            }
            return enemy != null;
        }
        return false;
    }
}
