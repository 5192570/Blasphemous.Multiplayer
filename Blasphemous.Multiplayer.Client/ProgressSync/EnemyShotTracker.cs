using System.Collections.Generic;
using Gameplay.GameControllers.Enemies.BellGhost;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Shared destruction for an enemy's projectiles (EnemyPropEvent, no protocol change). Every copy of
/// the shooter fires its own local projectile (the authority from its AI, followers from the relayed
/// attack), and each copy only hurts its own local Penitent. Without this, a shot that hits or is
/// struck down on one screen keeps flying on the others.
///
/// The authority numbers each shot and announces it (PropSpawned); a follower pairs announced numbers
/// with its own shots in firing order (whichever arrives first waits, up to <see cref="PairWindow"/>).
/// A paired shot that is destroyed locally by anything but the end of its life (hitting a player,
/// a wall, or being struck) announces PropBroken, and every other copy destroys its paired shot with
/// <see cref="ProjectileWeapon.ForceDestroy"/>. Expiry (lifetime, off-camera) stays local on purpose.
/// Projectiles are pooled: a reused object drops the number it had before.
/// One tracker per enemy handler.
/// </summary>
internal sealed class EnemyShotTracker
{
    private const float PairWindow = 1.5f;

    private struct Entry
    {
        internal EnemyShotTracker Tracker;
        internal int Index;
    }

    private static readonly Dictionary<ProjectileWeapon, Entry> Live = new Dictionary<ProjectileWeapon, Entry>();
    private static bool _applyingRemote;

    private readonly Enemy _owner;
    private readonly Dictionary<int, ProjectileWeapon> _byIndex = new Dictionary<int, ProjectileWeapon>();
    private readonly Queue<KeyValuePair<int, float>> _pendingIndices = new Queue<KeyValuePair<int, float>>();
    private readonly Queue<KeyValuePair<ProjectileWeapon, float>> _unlabeled = new Queue<KeyValuePair<ProjectileWeapon, float>>();
    private int _lastIndex;

    internal EnemyShotTracker(Enemy owner)
    {
        _owner = owner;
    }

    /// <summary>Any copy, right after its launcher fired.</summary>
    internal void OnLocalShot(Component projectile, bool isAuthority)
    {
        if (projectile == null || !EnemySyncManager.IsConnected) return;
        ProjectileWeapon weapon = projectile.GetComponent<ProjectileWeapon>();
        if (weapon == null) return;

        if (isAuthority)
        {
            int index = ++_lastIndex;
            Register(index, weapon);
            EnemyPropSync.Send(_owner, EnemySyncHandler.PropSpawned, index, weapon.transform.position);
            return;
        }

        DropExpired();
        if (_pendingIndices.Count > 0) Register(_pendingIndices.Dequeue().Key, weapon);
        else _unlabeled.Enqueue(new KeyValuePair<ProjectileWeapon, float>(weapon, Time.time));
    }

    /// <summary>Handler's ApplyRemotePropEvent.</summary>
    internal void ApplyRemote(byte op, int index, bool isAuthority)
    {
        if (op == EnemySyncHandler.PropSpawned)
        {
            if (isAuthority) return;
            DropExpired();
            while (_unlabeled.Count > 0)
            {
                ProjectileWeapon weapon = _unlabeled.Dequeue().Key;
                // Skip shots that already ended before their number arrived.
                if (weapon == null || !weapon.gameObject.activeInHierarchy) continue;
                Register(index, weapon);
                return;
            }
            _pendingIndices.Enqueue(new KeyValuePair<int, float>(index, Time.time));
            return;
        }

        if (op != EnemySyncHandler.PropBroken) return;
        if (!_byIndex.TryGetValue(index, out ProjectileWeapon target)) return;
        if (target == null || !Live.TryGetValue(target, out Entry entry) || entry.Tracker != this || entry.Index != index)
        {
            _byIndex.Remove(index);
            return;
        }
        if (!target.gameObject.activeInHierarchy) return;
        _applyingRemote = true;
        try
        {
            target.ForceDestroy();
        }
        finally
        {
            _applyingRemote = false;
        }
    }

    /// <summary>Authority change or death: forget pairing state (live shots keep their numbers).</summary>
    internal void ResetPairing()
    {
        _pendingIndices.Clear();
        _unlabeled.Clear();
    }

    private void Register(int index, ProjectileWeapon weapon)
    {
        Forget(weapon);
        _byIndex[index] = weapon;
        Live[weapon] = new Entry { Tracker = this, Index = index };
    }

    private void DropExpired()
    {
        float cutoff = Time.time - PairWindow;
        while (_pendingIndices.Count > 0 && _pendingIndices.Peek().Value < cutoff) _pendingIndices.Dequeue();
        while (_unlabeled.Count > 0 && _unlabeled.Peek().Value < cutoff) _unlabeled.Dequeue();
    }

    private static void Forget(ProjectileWeapon weapon)
    {
        if (!Live.TryGetValue(weapon, out Entry entry)) return;
        Live.Remove(weapon);
        if (entry.Tracker != null && entry.Tracker._byIndex.TryGetValue(entry.Index, out ProjectileWeapon current) && current == weapon)
            entry.Tracker._byIndex.Remove(entry.Index);
    }

    // ProjectileWeapon.BulletDestruction, every reason.
    internal static void OnDestruction(ProjectileWeapon weapon, bool expired)
    {
        if (weapon == null || !Live.TryGetValue(weapon, out Entry entry)) return;
        Forget(weapon);
        if (expired || _applyingRemote || entry.Tracker == null) return;
        EnemyPropSync.Send(entry.Tracker._owner, EnemySyncHandler.PropBroken, entry.Index, weapon.transform.position);
    }

    internal static bool InLifeEnded;
}

[HarmonyPatch(typeof(ProjectileWeapon), "OnLifeEnded")]
internal static class ProjectileWeaponLifeEndedPatch
{
    [HarmonyPrefix]
    private static void Prefix() => EnemyShotTracker.InLifeEnded = true;

    [HarmonyFinalizer]
    private static void Finalizer() => EnemyShotTracker.InLifeEnded = false;
}

[HarmonyPatch(typeof(ProjectileWeapon), "BulletDestruction")]
internal static class ProjectileWeaponDestructionPatch
{
    private static readonly AccessTools.FieldRef<ProjectileWeapon, bool> Destroyed =
        AccessTools.FieldRefAccess<ProjectileWeapon, bool>("_destroyed");

    [HarmonyPrefix]
    private static void Prefix(ProjectileWeapon __instance)
    {
        // BulletDestruction has no guard of its own; only the first call of a flight counts.
        if (Destroyed(__instance)) return;
        EnemyShotTracker.OnDestruction(__instance, EnemyShotTracker.InLifeEnded);
    }
}
