# Syncing debug-spawned enemies

**Status: implemented (protocol 16) and user-validated in game** with Fool, WheelCarrier and the crawler family (test plan below, all steps). Late-join replay is deferred.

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
- **Late joiners do not receive earlier debug spawns** (documented limitation). User-observed: a player who leaves and re-enters while the other stays does not see the earlier debug instances; killed instances leave nothing behind. Accepted for now: authored enemies are unaffected. Possible later: the server keeps live debug spawns per scene and replays them on `EnterScene`, dropping them when the scene empties or an `EnemyDeath` arrives.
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

**Result (user):** all seven steps work as intended. Step 6: re-entering while the other player stays does not bring back earlier debug instances (deferred late-join replay). Step 7: the debug enemy keeps working on the remaining client.

## Decisions (agreed)

1. Registry approach (`DebugEnemyRegistry`), not synthetic spawn points.
2. Protocol 15 → 16, one new packet type `EnemyDebugSpawn = 26` (op 0 spawn, op 1 clear).
3. Only `EnemySyncManager.Supports` types can be spawned while connected; others are refused.
4. Late-join replay deferred.

## As implemented

- **Request** (`DebugEnemySpawner.TryRequestNetworkSpawn`): the typing client validates the target, refuses unsynced types, resolves the final position (camera centre + floor search are local), and sends `op 0, scene, target, x, y`. `spawn clear` sends `op 1, scene`.
- **Server** (`receivePlayerEnemyDebugSpawn`): checks the sender is in that scene, target is `[a-z0-9]{1,64}`, coordinates finite; assigns `DEBUG|<sequence>|<target>`; sends the name-prefixed packet to everyone in the scene, **requester included**, so all clients spawn from the same message.
- **Apply** (`ApplyNetworkSpawn`): ignored if the client is in another scene or the target is unknown; spawns at the exact position (no second floor search), registers the instance under the server ID, names it `Debug<Prefab>_DEBUG|…`.
- **Identity** (`EnemyDeathSyncManager.TryResolveIdentity` / `TryResolveEnemy`): registry first, then authored spawn points. Damage reports and deaths for debug IDs apply directly to the registered instance (no pending-death queue). `ResetSession` clears the registry.
- **Clear** (`ApplyNetworkClear`): every client in the room removes its tracked debug instances.
