using System.Collections.Generic;
using System.Text;
using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// The boxes a sensor would see of the real Penitent, measured from the local one and stored
/// relative to its feet, so remote-player puppets (no colliders) can be tested with the same reach.
///
/// Which Penitent colliders count depends on the sensor: a CollisionSensor accepts the layers in its
/// sensorLayerDetection; any other sensor (CheckTrigger2D bridge) the Penitent-tagged ones. Layers the
/// physics matrix keeps apart from the sensor's layer are skipped. Each box is merged with its mirror
/// image so the result holds for either facing. Remeasured every <see cref="RefreshSeconds"/>; a
/// measurement that finds nothing (Penitent dead, colliders off mid-dodge) keeps the previous one.
/// Each footprint is logged once.
/// </summary>
internal static class PenitentFootprint
{
    private const float RefreshSeconds = 2f;
    private const int SensorCacheLimit = 512;

    private sealed class Entry
    {
        internal List<Bounds> Boxes;
        internal float MeasuredAt = float.NegativeInfinity;
    }

    private static readonly Dictionary<long, Entry> ByKey = new Dictionary<long, Entry>();
    private static readonly Dictionary<Collider2D, long> KeyBySensor = new Dictionary<Collider2D, long>();
    private static readonly HashSet<long> Logged = new HashSet<long>();

    /// <summary>Footprint boxes relative to the Penitent's position, or null when never measured.</summary>
    internal static List<Bounds> For(Collider2D sensor)
    {
        if (sensor == null) return null;
        long key = KeyFor(sensor);
        if (!ByKey.TryGetValue(key, out Entry entry))
        {
            entry = new Entry();
            ByKey[key] = entry;
        }
        if (Time.unscaledTime - entry.MeasuredAt >= RefreshSeconds)
        {
            entry.MeasuredAt = Time.unscaledTime;
            List<Bounds> measured = Measure(key);
            if (measured != null && measured.Count > 0) entry.Boxes = measured;
        }
        return entry.Boxes;
    }

    // Low 5 bits: sensor layer. Bit 5: tag mode. Bits 6+: CollisionSensor mask.
    private static long KeyFor(Collider2D sensor)
    {
        if (KeyBySensor.TryGetValue(sensor, out long key)) return key;
        if (KeyBySensor.Count >= SensorCacheLimit) KeyBySensor.Clear();
        CollisionSensor collisionSensor = sensor.GetComponent<CollisionSensor>();
        long layer = sensor.gameObject.layer & 31;
        key = collisionSensor != null
            ? ((long)(uint)collisionSensor.sensorLayerDetection.value << 6) | layer
            : (1L << 5) | layer;
        KeyBySensor[sensor] = key;
        return key;
    }

    private static List<Bounds> Measure(long key)
    {
        if (Core.Logic == null || Core.Logic.Penitent == null) return null;
        GameObject penitent = Core.Logic.Penitent.gameObject;
        if (!penitent.activeInHierarchy) return null;

        int sensorLayer = (int)(key & 31);
        bool tagMode = (key & (1L << 5)) != 0;
        uint mask = (uint)(key >> 6);
        Vector3 origin = penitent.transform.position;

        var boxes = new List<Bounds>();
        StringBuilder log = Logged.Contains(key) ? null : new StringBuilder();
        foreach (Collider2D collider in penitent.GetComponentsInChildren<Collider2D>(false))
        {
            if (collider == null || !collider.enabled) continue;
            int layer = collider.gameObject.layer;
            if (tagMode ? !collider.CompareTag("Penitent") : (mask & (1u << layer)) == 0) continue;
            if (Physics2D.GetIgnoreLayerCollision(sensorLayer, layer)) continue;

            Bounds local = collider.bounds;
            local.center -= origin;
            Bounds mirrored = local;
            mirrored.center = new Vector3(-local.center.x, local.center.y, local.center.z);
            local.Encapsulate(mirrored);
            boxes.Add(local);

            log?.Append($" [{collider.name} tag={collider.tag} layer={LayerMask.LayerToName(layer)} trigger={collider.isTrigger} " +
                $"size={collider.bounds.size.x:0.00}x{collider.bounds.size.y:0.00} offset={(collider.bounds.center - origin).x:0.00},{(collider.bounds.center - origin).y:0.00}]");
        }

        if (log != null && boxes.Count > 0)
        {
            Logged.Add(key);
            string filter = tagMode ? "tag=Penitent" : $"mask=0x{mask:X}";
            SharedDiagnosticLogger.Info($"[Footprint] sensorLayer={LayerMask.LayerToName(sensorLayer)} {filter} boxes={boxes.Count}:{log}");
        }
        return boxes;
    }
}
