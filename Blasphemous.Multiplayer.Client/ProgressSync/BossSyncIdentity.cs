using System;
using Gameplay.GameControllers.Bosses.ElderBrother;
using Gameplay.GameControllers.Entities;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Sync identities for bosses. A boss is one object placed in its own arena, so its class names it
/// (<c>BOSS|ElderBrother</c>) on every client without a spawn point. One row per synced boss.
/// </summary>
internal static class BossSyncIdentity
{
    private const string IdPrefix = "BOSS|";
    private static ElderBrother _elderBrother;

    internal static bool IsBossId(string id) => id != null && id.StartsWith(IdPrefix, StringComparison.Ordinal);

    internal static bool TryGetId(Enemy enemy, out string id)
    {
        id = enemy is ElderBrother ? IdPrefix + nameof(ElderBrother) : null;
        return id != null;
    }

    /// <summary>The boss in the loaded scene; false while it is absent or inactive.</summary>
    internal static bool TryGetEnemy(string id, out Enemy enemy)
    {
        enemy = null;
        if (id != IdPrefix + nameof(ElderBrother)) return false;
        if (_elderBrother == null) _elderBrother = UnityEngine.Object.FindObjectOfType<ElderBrother>();
        enemy = _elderBrother;
        return enemy != null;
    }
}
