using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Co-op "can this ground enemy walk to that player?", the vanilla rule from
/// NewFlagellantBehaviour.CanReachPosition: no more than 4 units of height between them, and floor
/// within 1 unit below every one of 10 points on the way (from 0.25 above the floor under the enemy, at
/// that height). A ledge or gap between them fails it. Used by <see cref="EnemySync"/> so an enemy that
/// sees a player it cannot reach goes for one it can (user: "if I can see but can't reach, I'll
/// disengage and seek another I can reach"), instead of idling at a ledge while another player
/// stands next to it.
/// </summary>
internal static class EnemyReach
{
    private const int Samples = 10;
    private const float MaxHeight = 4f;
    private const float FloorRange = 1f;
    private const float FeetSearch = 4f;
    private static readonly RaycastHit2D[] Hits = new RaycastHit2D[1];
    private static int _walkableMask = -1;

    internal static bool CanReach(Enemy enemy, Vector2 target)
    {
        if (enemy == null) return false;
        int mask = WalkableMask();
        if (enemy.EnemyBehaviour != null) mask |= enemy.EnemyBehaviour.BlockLayerMask.value;

        // Enemy pivots are not all at the feet (the acolyte's sits about 1.7 above them), so start from
        // the floor under the enemy. No floor found (mid-air): unknown, treat as reachable.
        Vector2 pivot = enemy.transform.position;
        if (Physics2D.LinecastNonAlloc(pivot + Vector2.up * 0.25f, pivot - Vector2.up * FeetSearch, Hits, mask) == 0) return true;
        Vector2 feet = Hits[0].point;
        if (Mathf.Abs(target.y - feet.y) > MaxHeight) return false;

        Vector2 from = feet + Vector2.up * 0.25f;
        Vector2 to = new(target.x, from.y);
        for (int i = 0; i < Samples; i++)
        {
            Vector2 point = Vector2.Lerp(from, to, (float)i / Samples);
            if (Physics2D.LinecastNonAlloc(point, point - Vector2.up * FloorRange, Hits, mask) == 0) return false;
        }
        return true;
    }

    private static int WalkableMask()
    {
        if (_walkableMask < 0) _walkableMask = LayerMask.GetMask("Floor", "OneWayDown");
        return _walkableMask;
    }
}
