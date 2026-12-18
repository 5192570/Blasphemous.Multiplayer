# <Display name> (`<Class>`)

| | |
| --- | --- |
| Spawn targets | `<target>` (`<Prefab>` / `<ID>`) |
| Handler | `<Class>EnemySyncHandler.cs` |
| Status | Validated (user, B#) / Partly validated / Implemented, untested |
| Combat | R / H / G / X (see [README](README.md#legend)) |
| Parry | none / two-way core (`hash`) / own code |
| Execution | not executable / disabled online |
| Reach rule | yes / no |

## Vanilla

What the game does (decompiled code, prefab export). AI driver (tree, state machine, code), senses, movement, attacks, hurt, death, parry and recovery.

## Sync design

- **Authority:** what it runs, what it patches.
- **Followers:** what is turned off, what comes from snapshots, SpecialState values.
- **Attacks:** relay and replay.
- **Hits and death:** reaction, death presentation.

## Vanilla quirks (not fixing)

- Behaviour that is the same offline, with the evidence.

## Open

- Open items (also in [../TESTING.md](../TESTING.md)) and known issues.

## History

- `hash`: what changed and why (bug, cause, fix). Test results with their IDs.
