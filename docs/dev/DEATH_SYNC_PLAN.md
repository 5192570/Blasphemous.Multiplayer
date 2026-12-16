# Player death in multiplayer: plan

**Status:** plan agreed with the user, not implemented. No code before step D0.

## Goal

When playing online, one player's death should not send only that player through the vanilla death and world reset. The full vanilla game over happens only when every player is down. A teammate can revive a downed player.

## Vanilla behaviour (decompiled source)

- `Penitent.OnUpdate`: once `Status.Dead` is true, it sets `LogicStates.PlayerDead` and fires `Penitent.OnDead` once (`DeathEventLaunched`).
- `OnDead` listeners:
  - `GuiltManager.OnPenitentDead` drops a **Guilt Fragment** at the death spot (`AddDrop`). Each fragment lowers Fervour gain, max Fervour and Tears of Atonement gain, through the `GuiltConfig` curves, capped at `maxDeathsDrops`. With `DropTearsAlongWithGuilt` the player's Tears are also put into the fragment. Touching the fragment recovers it.
  - `InventoryManager.OnPenitentDead` notifies equipped items.
  - `UIController.OnDead` hides menus.
  - `DeadScreenWidget.OnDead` shows "You died". After a key press it calls `Penitent.Respawn()`. Variants exist for Boss Rush, Miriam and Demake, and for `SpawnManager.AutomaticRespawn`.
- `Penitent.Respawn()` does three things:
  - `EnemySpawner.Reset()`;
  - `Persistence.RestoreStored()`, which appears to restore the snapshot stored at the last shrine (to confirm in D0);
  - `SpawnManager.Respawn()`, which loads the last Prie Dieu scene.
- Death routes to cover: damage to 0 HP, abyss fall (`Death Fall`), spikes (`Death Spike`), and instant kills.
- The base mod only syncs the death animation (`OtherPlayerScript` handles the `Death`, `Death Spike` and `Death Fall` states).

## Agreed model

Each player is in one of these states.

| State | Entered when | Result |
| --- | --- | --- |
| **Alive** | normal play | — |
| **Downed** | killed by damage, body still on the map | Body stays where it fell. Input blocked, enemies ignore the player. No guilt drop yet. A teammate can revive. The player can choose to give up. |
| **Self-resurrection** | a downed player gives up; or abyss/spike death (no body to revive), while a charge is left | Vanilla death **without the world reset**: guilt drop, "You died", respawn at the last shrine. The player is **alive** again: they can walk back to help and to recover the fragment. **Costs more than a real game over** (see below). Uses one charge. |
| **Stuck** | the player would self-resurrect but has no charge left | Stays on the "You died" screen. Counts as down. Released by the next world reset (any player resting at a Prie Dieu), then respawns at their shrine; or by a game over. |
| **Game over** | every connected player is downed or stuck at the same time, in any scene (a self-resurrected player is alive and does not count) | Real vanilla death for everyone: guilt drop, "You died", world reset, each player respawns at their own shrine. |

**Revive:** a teammate holds interact at the downed body. Defaults: **5 seconds**, **half HP**. Both are config values.

Interrupting a revive (the reviver is hit, pushed away, or lets go) does not reset it at once. The progress **holds for a few seconds, then decays** back toward zero. This way, an enemy combo or a knockback does not wipe it, and the reviver can resume. The hold time and decay rate are config values (defaults to choose when implementing).

**Boss arenas:**
- Giving up is not offered.
- A downed player watches the fight.
- When the boss dies, downed players get up in the same room.
- If everyone in the arena is downed, it is a game over.

**Self-resurrection cost** (agreed, all configurable):
- A Guilt Fragment as in vanilla.
- Plus the player's Tears of Atonement go into the fragment (the game's own `DropTearsAlongWithGuilt` mechanism), recovered together.
- Plus flasks are **not** refilled. This pushes players to rest at a Prie Dieu (world reset), so staying together pays off.
- **Limited charges** per player (config, default **1**; two was judged too forgiving). Charges come back on every world reset (Prie Dieu, synced) and on a game over.
- A real game over keeps the vanilla cost only.

**Disconnect:** if the last living player disconnects, the downed and stuck players get a game over.

**Excluded modes:** Boss Rush, Miriam challenges and Demake stay fully vanilla (for now; not reached in play yet).

## Open questions

None at plan level. Defaults for the revive hold and decay times are chosen at D3.

Related co-op rules (Prie Dieu world reset, boss rooms): [COOP_RULES_NOTES.md](COOP_RULES_NOTES.md).

## Steps

| Step | What | Done when |
| --- | --- | --- |
| D0 | **Probe:** log every death route (damage, abyss, spikes, instant kill), the `OnDead` listeners, what `RestoreStored` restores, and what the other player sees. Opt-in, removed after. | Each route and its call order is known. Choose between stopping the death before `Status.Dead` (a custom downed state) and holding vanilla's `OnDead` consequences. |
| D1 | **Downed state** online when a teammate is alive. No dead screen, no guilt drop. Enemies stop targeting the downed puppet. Network message for player state. | Host and guest both see the downed body; no world reset. |
| D2 | **Game over** when all players are downed: release the vanilla death chain for each. | Both see the death screen and respawn at their own shrine. |
| D3 | **Revive:** hold interact 5 s near the body → the downed player gets up with half HP. Interrupted progress holds, then decays. Config values. | Works both ways. |
| D4 | **Self-resurrection:** give-up key while downed; abyss/spike deaths go straight here. Vanilla death minus `EnemySpawner.Reset`/`RestoreStored`, plus the extra cost. Charges, reset by world reset and game over; the stuck state when none are left. | Player respawns at their shrine; the other player's world is untouched; the fragment can be recovered; with no charge left the player waits on the death screen until a Prie Dieu rest. |
| D5 | **Boss arenas:** no give-up; auto-revive when the boss dies. | Tested on one boss. |
| D6 | **Edge cases:** disconnects, scene changes of the reviver, excluded modes. | — |
