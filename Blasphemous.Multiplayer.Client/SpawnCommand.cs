using Blasphemous.CheatConsole;
using Blasphemous.Multiplayer.Client.ProgressSync;
using Framework.Managers;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client;

/// <summary>
/// Debug spawning commands and read-only prefab diagnostics.
/// </summary>
public sealed class SpawnCommand : ModCommand
{
    protected override string CommandName => "spawn";

    protected override bool AllowUppercase => false;

    protected override Dictionary<string, Action<string[]>> AddSubCommands()
    {
        var commands = new Dictionary<string, Action<string[]>>
        {
            { "help", Help },
            { "probe", Probe },
            { "catalog", Catalog },
            { "clear", Clear },
        };

        foreach (DebugEnemySpawner.Target target in DebugEnemySpawner.Targets)
        {
            DebugEnemySpawner.Target captured = target;
            commands.Add(captured.Command, parameters => Spawn(parameters, captured));
        }

        return commands;
    }

    private void Help(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;

        Write("spawn <target> [-relative center]: Spawn at the centre of the camera view (finds the floor below for ground enemies)");
        Write("spawn <target> -scene x y: Spawn at exact scene/world coordinates (HP labels show authored -scene x y)");
        var names = new List<string>();
        foreach (DebugEnemySpawner.Target target in DebugEnemySpawner.Targets) names.Add(target.Command);
        Write("Targets: " + string.Join(", ", names.ToArray()));
        Write("spawn clear: Remove every remaining debug-spawned enemy object in this room (no death or reward events)");
        Write("spawn catalog: List every loaded enemy prefab with its ID, type and sync/spawn support");
        Write("spawn probe: Inspect loaded enemy prefab sources without spawning or modifying anything");
        Write("Multiplayer: only synced types spawn, for everyone in the room; clear is room-wide");
    }

    private void Probe(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;

        EnemyPrefabProbe.Run(Write);
    }

    private void Catalog(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;

        EnemyPrefabCatalog.Describe(Write);
    }

    private void Clear(string[] parameters)
    {
        if (!ValidateParameterList(parameters, 0)) return;

        Write(DebugEnemySpawner.RequestClear());
    }

    private void Spawn(string[] parameters, DebugEnemySpawner.Target target)
    {
        string enemyName = target.Command;
        Vector3 position;
        bool findFloor;

        // `spawn <target>` alone is shorthand for `spawn <target> -relative center`.
        if (parameters.Length == 0 || (parameters.Length == 2 && parameters[0] == "-relative" && parameters[1] == "center"))
        {
            if (!TryGetCameraCenter(out position, out string cameraError))
            {
                Write(cameraError);
                return;
            }
            findFloor = true;
        }
        else if (parameters.Length == 3 && parameters[0] == "-scene" &&
            TryParseCoordinate(parameters[1], out float x) && TryParseCoordinate(parameters[2], out float y))
        {
            position = new Vector3(x, y, 0f);
            findFloor = false;
        }
        else
        {
            Write($"Usage: spawn {enemyName} [-relative center] | spawn {enemyName} -scene x y");
            Write($"Coordinates must use invariant numeric format, for example: spawn {enemyName} -scene -560 12");
            return;
        }

        DebugEnemySpawner.TrySpawn(target, position, findFloor, out string message);
        Write(message);
    }

    private static bool TryGetCameraCenter(out Vector3 position, out string error)
    {
        position = Vector3.zero;

        if (Core.Logic.CameraManager == null || Core.Logic.CameraManager.ProCamera2D == null ||
            Core.Logic.CameraManager.ProCamera2D.GameCamera == null)
        {
            error = "The game camera is unavailable; spawn requires an active gameplay scene.";
            return false;
        }

        Camera camera = Core.Logic.CameraManager.ProCamera2D.GameCamera;
        float depth = Mathf.Abs(camera.transform.position.z);
        position = camera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, depth));
        position.z = 0f;
        error = null;
        return true;
    }

    private static bool TryParseCoordinate(string parameter, out float value)
    {
        return float.TryParse(parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
