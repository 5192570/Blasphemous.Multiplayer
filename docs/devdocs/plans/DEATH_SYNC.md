# Player death in multiplayer: plan

**Status:** implemented (D1 to D5), untested in game: [../architecture/DEATH.md](../architecture/DEATH.md). The D0 probe was folded into the build as `[CoopDeath]` logs. The rules below stay as the agreed design.

## Goal

When playing online, one player's death should not send only that player through the vanilla death and world reset. The full vanilla game over happens only when every player is down. A teammate can revive a downed player.

## Vanilla behaviour (decompiled source)

- `Penitent.OnUpdate`: once `Status.Dead` is true, it sets `LogicStates.PlayerDead` and fires `Penitent.OnDead` once (`DeathEventLaunched`).
- `OnDead` listeners:
  - `GuiltManager.OnPenitentDead` drops a **Guilt Fragment** at the death spot (`AddDrop`). Each fragment lowers Fervour gain, max Fervour and Tears of Atonement gain, through the `GuiltConfig` curves, capped at `maxDeathsDrops`. With `DropTearsAlongWithGuilt` the player's Tears are also put into the fragment. Touching the fragment recovers it.
  - `InventoryManager.OnPenitentDead` notifies equipped items.
  - `UIController.OnDead` hides menus.
  - `DeadScreenWidget.OnDead` shows "You died". After a key press it calls `Penitent.Respawn()`. Variants exist for Boss Rush, Miriam and Demake, and for `SpawnManager.AutomaticRespawn` (only the developer console's `invincible` command turns that on).
- `Penitent.Respawn()` does three things:
  - `EnemySpawner.Reset()`;
  - `Persistence.RestoreStored()`: a stat refill and a save, not a world snapshot (see D0 groundwork below);
  - `SpawnManager.Respawn()`, which loads the last Prie Dieu scene.
- Death routes: see D0 groundwork below.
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
- A downed player watches the fight: the camera stays on the arena, and the body lies there in the death pose. Enemies and the boss ignore it (no target, no damage). The player cannot move.
- A teammate can revive them during the fight, as anywhere else (user).
- When the boss dies, downed players get up in the same room.
- If everyone in the arena is downed, it is a game over.
- Camera: with the recommended approach (D0 groundwork, item 6) the downed Penitent stays in the scene, so the camera keeps following the body and shows the arena around it. Following the living teammate instead is **not** wanted (user).
- The downed player needs clear feedback that they are down and waiting for a revive (user), e.g. a short on-screen line and the revive progress.

**Self-resurrection cost** (agreed, all configurable):
- A Guilt Fragment as in vanilla.
- Plus the player's Tears of Atonement go into the fragment (the game's own `DropTearsAlongWithGuilt` mechanism), recovered together.
- Plus flasks are **not** refilled. This pushes players to rest at a Prie Dieu (world reset), so staying together pays off.
- **Limited charges** per player (config, default **1**; two was judged too forgiving). Charges come back on every world reset (Prie Dieu, synced) and on a game over.
- A real game over keeps the vanilla cost only.

**Disconnect:** if the last living player disconnects, the downed and stuck players get a game over.

**Excluded modes:** Boss Rush, Miriam challenges and Demake stay fully vanilla (for now; not reached in play yet).

## D0 groundwork (code reading, not tested in game)

Read from the decompiled game code. The D0 probe still has to confirm the call order in play.

**1. Every death route ends in `Entity.KillInstanteneously()`.**

| Route | Code | Body left? |
| --- | --- | --- |
| Damage to 0 HP | `Entity.Damage(float)` → life ≤ 0 → `KillInstanteneously()` | yes |
| Hard landing | `PenitentAttackAnimations.DamageByFall`: a fall that would take most of the life sets `IsSmashed` and plays `Death Fall`; `PlayerDeathFallBehaviour` then calls `Kill()` | yes |
| Abyss | `CheckTrap` on an `AbyssTrap`/`UnnavoidableTrap` collider: life 0, `KillInstanteneously()`, controller off, camera stops following vertically, event `PENITENT_KILLED`/`ABYSS` | no |
| Endless fall | `FreeFallSensor`: falling for more than 5 s → `KillInstanteneously()`, controller off | no |
| Spikes | `CheckTrap` on a `SpikeTrap`: `IsImpaled`, life 0, `KillInstanteneously()`, controller off, event `PENITENT_KILLED`/`SPIKES`; animator trigger `DEATH_SPIKE` | no (impaled) |
| HW trap | `CheckTrap` on an `HWTrap`: a forced Heavy hit for the whole life | yes |
| Scripted | e.g. `BlindBabyGrabManager` (boss grab) → `Kill()` | depends |
| Menu reset | pause menu `InGameMenuWidget.Reset`, `OptionsWidget.Option_Reset`, `MapMenuWidget` → `KillInstanteneously()`: the player chooses to go back to the last shrine | yes, but on purpose |
| Console | `kill` command | — |

The death animation (`DEATH` trigger) is set by the Penitent's `AnimatorInyector` once `Status.Dead` is true and the player is not dead in the air (`AirHurtBehaviour` sets `IsDeadInAir` for deaths mid-air).

**2. What `KillInstanteneously()` fires at once**, before `OnDead`:
- `Status.Dead = true`, life 0.
- The static `Entity.Death` event. Listeners: `Penitent.OnEntityDead` (sets `CHERUB_RESPAWN`, turns abilities and traits off, removes the enemy layer from the Penitent's damage area), `PenitentSword`, `ExecutionController`, `ChaliceEffect`, two achievements, and PlayMaker `EntityDead` actions in scene scripts (they fire for any entity, so scripts can react to the player's death).
- The entity's own `OnDeath`/`OnEntityDeath`, and the events `ENTITY_DEAD` and the entity's dead event.

**3. Next frame, `Penitent.OnUpdate`** sets `LogicStates.PlayerDead` and `PlayerCurrentLife = -1`, then fires `Penitent.OnDead` once. Listeners besides those listed above:
- `GuiltManager`: the fragment goes to the **last safe guilt position** (`LevelManager.LastSafeGuiltPosition`/`Level`, or the level's override), not the exact death spot. No fragment in `DontGenerateGuilt` levels or when `Penitent.GuiltDrop` is false. Not in Boss Rush or Demake.
- `DeadScreenWidget`: `SpawnManager.AutomaticRespawn` respawns at the last safe position with no dead screen. Only the developer console's `invincible` command sets it (no scene does, as far as the code shows), so it needs nothing online. Boss Rush, Miriam and Demake have their own endings; otherwise the dead screen, then `Penitent.Respawn()`.
- **Enemies:** the Runner switches to idle and turns its behaviour off for good; the vicious dasher and the new flagellant set `_targetIsDead`; the Jumper sets `IsPlayerDead`. Others read `LogicStates.PlayerDead` (WaxCrawler attack area off, BellGhost, PontiffHusk melee, Piety boss) or `Penitent.Status.Dead` (the generic `EnemyAI` stops chasing, `EnemyBumper`).
- **Consequence online, already today:** when the scene authority's player dies, these reactions run on the authority's enemy copies, which drive everyone's enemies. They may stop attacking the living teammate until the dead player respawns elsewhere and the authority passes to the teammate (the length of the dead screen). Worth a look in game; the downed state must not let them fire.

**4. Respawn.**
- `RestoreStored()`: refills life and flasks; Fervour to max if the Prie Dieu alms level is above 1, else 0; resets item effects; saves the game. **There is no world snapshot.**
- `EnemySpawner.Reset()` only clears the consumed spawn points, so killed enemies come back on the next scene load. That is the whole "world reset" of a death.
- The mod's shared world reset hooks `EnemySpawner.RespawnDeadEnemies` (the Prie Dieu rest), not `Reset`. So today a death resets only the dying player's own consumed spawns, not the teammate's world.
- Self-resurrection (D4) is therefore the vanilla dead-screen flow minus `EnemySpawner.Reset()`, with the flask count kept (`RestoreStored` refills it; restore the old count after it, or skip that line).

**5. Getting up again is possible.** `Entity.Revive()` exists (full life, `Status.Dead = false`), and the Penitent's `AnimatorInyector` already re-enables the animator and clears the death trigger when `Status.Dead` turns false. A revive would also have to undo `Penitent.OnEntityDead` (abilities, traits, enemy layer), and reset `DeathEventLaunched`, the logic state, `PlayerCurrentLife`, `IsDeadInAir`/`IsSmashed`.

**6. Recommendation for D1 (to confirm with the D0 probe):** stop the death **before** `Status.Dead`, with a prefix on `Entity.KillInstanteneously()` for the local Penitent, on the routes that leave a body (damage, hard landing, HW trap), when the downed rules apply. Then none of the listeners in 2 and 3 fire: no enemy freezes, no scene-script death events, no guilt, no dead screen. The cost: the downed state plays the death animation itself, blocks input, turns the damage area off, and enemies must drop the downed player as a target (EnemySync's committed target for the authority's enemies; the puppet's downed flag on the other side). The other choice, letting the death happen and holding only `OnDead`, still fires `Entity.Death`, the scene scripts and the enemies' `Status.Dead` checks, so it looks worse.

**7. Decided (user):**
- The pause menu's reset option (and the same option in the options and map menus) kills the player on purpose, so they restart at their last Prie Dieu; players use it when stuck. Online it **counts as giving up**: self-resurrection with its full cost (the charge, the fragment with the Tears, no flask refill), and no world reset. With no charge left, the player is stuck as for any other self-resurrection.

## Open questions

Plan level: none. Defaults for the revive hold and decay times are chosen at D3. The D0 groundwork question is decided (7 above).

Related co-op rules (Prie Dieu world reset, boss rooms): [COOP_RULES.md](COOP_RULES.md).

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
