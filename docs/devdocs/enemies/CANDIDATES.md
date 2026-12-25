# Candidates: enemies not yet synced

Every regular enemy class found in the level scan now has a handler. The newer ones are untested in game: see their pages in [README.md](README.md) and [../TESTING.md](../TESTING.md).

## Known gaps

- The `ChainedAngel` carried by a processioner (no spawn point, so no shared identity).
- The demake variants, bosses (their own work) and scripted one-off objects.
- Parries on the ghost knight, flying portrait and lance angel stay local.

Spawning tiers for the debug spawner (flyers, room-object enemies, excluded prefabs) are in [../architecture/DEBUG_TOOLS.md](../architecture/DEBUG_TOOLS.md#not-yet-spawnable-tiers).
