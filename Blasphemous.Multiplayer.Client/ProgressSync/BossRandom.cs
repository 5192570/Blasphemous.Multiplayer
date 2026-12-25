using System.Collections.Generic;
using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.Penitent;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// The random numbers of a boss's attacks, equal on every copy (docs/devdocs/architecture/BOSS_REPLAY.md).
/// <see cref="BossCodePatch"/> sends every UnityEngine.Random call in the bosses' code here. A number
/// depends on the running attack, on the place in the code that asks, and on how often that place has
/// asked since the attack started. Places do not disturb each other, so two copies stay equal even
/// when their frames do not line up. Without a synced fight this is plain UnityEngine.Random.
/// </summary>
internal static class BossRandom
{
    // Per channel: place in the code -> numbers drawn since the attack started.
    private static readonly Dictionary<int, int>[] Drawn = { new(), new() };

    internal static void Restart(int channel) => Drawn[channel].Clear();

    internal static float Range(float min, float max, int site) =>
        TryNext(site, out float value) ? min + (max - min) * value : Random.Range(min, max);

    internal static int Range(int min, int max, int site)
    {
        if (!TryNext(site, out float value)) return Random.Range(min, max);
        return max <= min ? min : min + Mathf.Min((int)(value * (max - min)), max - min - 1);
    }

    internal static float Value(int site) => TryNext(site, out float value) ? value : Random.value;

    internal static Vector3 InsideUnitSphere(int site)
    {
        if (!TryNext(site, out float x) || !TryNext(site, out float y) || !TryNext(site, out float z) || !TryNext(site, out float length))
            return Random.insideUnitSphere;
        return new Vector3(x * 2f - 1f, y * 2f - 1f, z * 2f - 1f).normalized * length;
    }

    // The lowest bit of a site is its channel.
    internal static bool TryNext(int site, out float value)
    {
        value = 0f;
        BossReplayHandler fight = BossReplayHandler.Running(site & 1);
        if (fight == null) return false;
        Dictionary<int, int> drawn = Drawn[site & 1];
        drawn.TryGetValue(site, out int count);
        drawn[site] = count + 1;
        value = (Mix(Mix((uint)fight.Seed, (uint)site), (uint)count) & 0xFFFFFF) / (float)0x1000000;
        return true;
    }

    internal static uint Hash(string text)
    {
        uint hash = 2166136261;
        foreach (char letter in text) hash = unchecked((hash ^ letter) * 16777619);
        return Mix(hash, 0);
    }

    internal static uint Mix(uint a, uint b)
    {
        unchecked
        {
            uint hash = a ^ (b + 0x9E3779B9 + (a << 6) + (a >> 2));
            hash ^= hash >> 16;
            hash *= 0x85EBCA6B;
            hash ^= hash >> 13;
            hash *= 0xC2B2AE35;
            return hash ^ (hash >> 16);
        }
    }
}

/// <summary>
/// Whom a boss's attack aims at. <see cref="BossCodePatch"/> sends the bosses' reads of the Penitent's
/// position here. In a synced fight the answer is the player the authority chose for the running
/// attack; otherwise the local Penitent, as in vanilla. Reads of anything but the position (stats,
/// input, whether the Penitent was hit) stay local on purpose.
/// </summary>
internal static class BossAim
{
    internal static Transform TransformOf(Penitent penitent, int channel)
    {
        Transform target = Target(penitent, channel);
        return target != null ? target : penitent.transform;
    }

    internal static Vector3 PositionOf(Penitent penitent, int channel)
    {
        Transform target = Target(penitent, channel);
        return target != null ? target.position : penitent.GetPosition();
    }

    private static Transform Target(Penitent penitent, int channel)
    {
        BossReplayHandler fight = BossReplayHandler.Running(channel);
        if (fight == null || penitent != Core.Logic.Penitent) return null;
        GameObject target = fight.AimTarget;
        return target == null ? null : target.transform;
    }
}
