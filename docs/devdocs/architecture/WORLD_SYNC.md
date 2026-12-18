# World sync

Shared world state other than enemies.

## Decor breakables (`BreakableSyncManager.cs`)

**Validated (user):** C1 (`a0739ff`) breaks sync, a rest restores them on both screens, simultaneous hits give no error; C2 (`34588a5`) a player entering later finds the breaks applied (needs the rebuilt server).

- The game keys a `BreakableObject` by object name plus level name and keeps broken ones in `Core.Logic.BreakableManager` until a Prie Dieu or respawn resets them: session-only state, never saved as progress.
- **Same scene:** the receiver runs the native `Damage()`, so the break animation, sound, collider, `OnBreak` listeners and the manager entry happen as vanilla. Only the breaker's equipment effects (`InventoryManager.OnBreakBreakable`) are skipped.
- **Another scene:** only the manager entry is added. Vanilla applies that list on load only in scenes with a persistence snapshot, so `ApplyKnownBreaksOnLoad` does it once per load for the rest, in the broken pose and without effects.
- Message: `BreakableBroken` (27).
- Not proven: whether a break that reveals something is synced live or only via the reset.

## Prie Dieu world reset (`WorldResetManager.cs`)

**Validated (user).** Resting at a Prie Dieu respawns dead enemies and restores breakables for everyone: `RespawnDeadEnemiesSync_Patch` broadcasts `WorldReset` when `EnemySpawner.RespawnDeadEnemies` runs, and the receiver runs the same native respawn. The server relays it only to players in the same scene.

**Room restriction (validated, user retest):** `PrieDieuRoomRestriction_Patch` (`ProgressSync/Helpers/PersistentObjects/PrieDieuHelper.cs`) hides and blocks the Prie Dieu unless every connected player is in the same scene. Planned: a config toggle ([../plans/COOP_RULES.md](../plans/COOP_RULES.md)).

**Known issue (code reading, untested):** penitence PE02 calls `RespawnDeadEnemies()` on every scene load, which the patch would broadcast as a world reset. See [../BACKLOG.md](../BACKLOG.md#open-issues).

A player's own death resets only that player's consumed spawns (`EnemySpawner.Reset`), not the teammate's world ([../plans/DEATH_SYNC.md](../plans/DEATH_SYNC.md)).
