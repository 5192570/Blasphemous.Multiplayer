# Design proposal: syncing debug-spawned enemies

**Status: proposal, not implemented. Needs the user's agreement before coding.** Written from a read of the current client/server code; nothing here is tested.

## Goal

In multiplayer, `spawn <target> ...` produces the **same** enemy on every client in the room. The scene host runs its AI, followers see a puppet, and damage and death sync exactly as for authored enemies. This is the one-time infrastructure step; per-family sync adapters stay separate work.

## What the code already gives us

- **Every enemy packet identifies the enemy by a plain string.** `EnemyPosition`, `EnemyHit`, `EnemyDamageReport`, `EnemyDeath`, `EnemyAttack`, `EnemyStateReport` and `EnemyExecutionStarted` all carry `sceneName`, `spawnPointId` (string), `generation`, `epoch`, `revision`. The **server never interprets `spawnPointId`**; it only checks the scene, host and epoch. A debug instance with an agreed ID string can use all existing packets unchanged.
- **Authority is per scene** (`SceneAuthorityManager`). Debug instances inherit it with no change.
- **Offline, debug instances already get `EnemySync` and their handler** (logs show `addedSync=True`, identity `<unresolved>`).

## What is missing

1. **Client identity is tied to authored spawn points.** `EnemyDeathSyncManager` resolves enemy ↔ ID via `TryFindSpawnPoint` (11 call sites) and reads `point.SpawnedEnemy`. Pending damage/death reconciliation is keyed by spawn point too. A debug instance has no spawn point, so it stays `<unresolved>`.
2. **Nothing creates the instance on the other clients.**
3. **Unsupported types would desync.** An enemy type without a sync handler would run its own AI on every client. In multiplayer, only `EnemySyncManager.Supports` types (today Fool, WheelCarrier, the crawler family) may be spawned.

## Proposed design

### Identity: a debug registry beside the spawn-point lookup (recommended)

- `DebugEnemyRegistry`: `Dictionary<string id, Enemy>` plus the reverse map, for the current scene.
- ID format: `DEBUG|<serverSequence>|<prefabName>`. The server's sequence number never repeats in a session, so stale packets can't hit a newer instance. Generation is always `0`.
- In `EnemyDeathSyncManager`, put one resolver in front of the spawn-point code: *if the ID starts with `DEBUG|`, use the registry; otherwise the existing path.* The 11 `TryFindSpawnPoint` uses become one helper each way (enemy → ID, ID → enemy).
- Pending reconciliation (packets that arrive before the enemy exists) is **not** extended. Debug packets for an unknown ID are dropped and logged; the next snapshot heartbeat corrects state.

*Rejected alternative:* create a synthetic `EnemySpawnPoint` per debug spawn, so existing code works unchanged. It would need reflection into private fields and would pull the enemy back into native spawn persistence (consumed spawners, Prie Dieu respawn), which the offline spawner deliberately avoids.

### Coordination: server-assigned spawns (one new packet)

1. The **typing client** resolves the position (camera centre plus floor search, or exact `-scene`), then sends `EnemyDebugSpawn` request: scene, target command, x, y.
2. The **server** checks the sender is in that scene, assigns `DEBUG|<seq>|<prefab>`, and broadcasts the spawn to **every player in the scene, sender included**.
3. **Each client** instantiates through the existing `DebugEnemySpawner` path at that exact position and registers the ID. `EnemySync` then resolves authority from the scene host as usual.
4. `spawn clear` in multiplayer sends a clear for the IDs the sender spawned; the server relays it to the scene and each client destroys those registry entries.

New: one `NetworkType` value (`EnemyDebugSpawn = 26`, with an op byte for spawn/clear) and **protocol version 15 → 16**. Server: one receive handler and a per-session sequence counter.

### Scope of the first version

- Both players already in the same scene; one Fool. Then WheelCarrier and crawlers.
- **Late joiners do not receive earlier debug spawns** (documented limitation). Possible later: the server keeps live debug spawns per scene and replays them on `EnterScene`, dropping them when the scene empties or an `EnemyDeath` arrives.
- Room transitions: instances die with the room on every client, as offline. IDs are not reused.
- Authority hand-off when the host leaves: same path as authored enemies; to be tested, not assumed.

## Test plan (both clients, same room)

1. P1 spawns a Fool: it appears on both screens at the same spot, and both views follow the scene host's AI.
2. Movement, HP, attacks and death match on both sides (HP labels help).
3. P2 spawns one: same result, and the host still runs the AI.
4. `spawn clear` removes it on both clients.
5. Unsupported target in multiplayer: refused with a clear message.
6. Leave and re-enter: no ghost instances; new spawns work.
7. Host leaves the room mid-fight: hand-off behaves like authored enemies (observe; don't assume).

## Decisions needed from the user

1. Registry approach (recommended) vs synthetic spawn points.
2. Protocol bump to 16 with one new packet type: acceptable?
3. Allow only already-synced types in multiplayer (recommended), or allow any target with "unsynced" warnings?
4. Late join replay now, or later?
