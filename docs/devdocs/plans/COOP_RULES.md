# Co-op rules (plan)

**Status:** item 1 works today apart from its config toggle, which is not built. Item 2 is implemented as the host's prompt, untested; the R0 to R3 plan below is kept as the record. New work still needs the user's agreement before code.

## 1. Prie Dieu world reset needs everyone in the same room

**Wanted:** a Prie Dieu rest (which resets the world for everyone) is allowed only when every connected player is in the same room. Make this a config toggle; **restricted** is the default.

**What the code does today:**
- `ProgressSync/Helpers/PersistentObjects/PrieDieuHelper.cs` (`PrieDieuRoomRestriction_Patch`) already hides and blocks the Prie Dieu prompt unless every connected player's `CurrentScene` equals the local scene.
- The reset message (`WorldReset`) is then relayed by the server only to players in the same scene.

**Retested (user):** the restriction works; the earlier memory predated it. Nothing to fix. If a gap ever shows up, check:
- whether `CurrentScene` of the other player is stale or empty in that case (the check would then pass wrongly);
- whether each player kneeling at their own shrine counts as a reset for both.

Collect logs of both players while it happens.

**Then:** add the config toggle (restricted by default). When unrestricted, the reset should still reach every player, wherever they are. That is a server relay change, since today it only reaches the same scene.

## 2. Entering a boss room with several players

**Problem:** boss fights start when one player enters the boss scene. With several players, the others may be elsewhere, and a player wandering off during the fight can desync it.

**Wanted:**
1. The transition into the boss room stays **locked** until every player is in the room just before it.
2. Once a player has entered the boss room, every other room/scene transition is turned off for all players, except the one into the boss room. Nobody can wander off and cause desync.

**Findings (decompiled code and the prefab ref, read-only; nothing tested in game):**

*How the game marks a boss.*
- There is no "boss level" flag in the level config (`LevelInitializer` only has guilt settings: `Default`, `OverridePosition`, `NotInThisScene`, `DontGenerateGuilt`).
- A boss scene holds a `BossFightManager` (`Gameplay.GameControllers.Bosses.BossFight`). Scene scripting calls its `StartBossFight(bool)`; it shows the boss life bar, sets `IsFightStarted` and invokes `onStartBossFight`. The boss's `OnDeath` runs its private `OnDeathBoss`: hides the bar, clears `IsFightStarted`, invokes `onFinishBossFight`. These two are the natural hooks for "fight started" and "fight over". The Amanecidas use `AmanecidasFightSpawner`, which also goes through a `BossFightManager`.
- Defeat flags are named after the boss scene: `BossFightManager.AddProgressToAC43` builds `currentLevel.LevelName + "_BOSSDEAD_AC43"`, and the game's own completion data (`Resources/game completion data/Completion Data.asset`, `bossDeadFlags`) lists `D01Z06S01`, `D02Z05S01`, `D03Z04S01`, `D04Z04S01`, `D05Z01S13`, `D08Z01S01`, `D17Z01` (zone only, the Warden), `D09Z01S03`, `D06Z01S25` with the `_BOSSDEAD` suffix. The mod's `Data/FlagStates.cs` adds `D07Z01S02` (Escribar), `D20Z02S08` (Sierpes), `D01BZ08S01` (Isidora), and the Amanecidas, Laudes and Perpetva flags, which are not scene-named. The same data lists seven `CONFESSOR_n_ARENACOMPLETED` arena flags, also lock-in fights.
- So a boss-scene table can start from those flags, but three things need the game itself: the Warden's exact scene, the scenes of the Amanecidas, Laudes and Perpetva, and whether every boss scene really has a `BossFightManager`. A probe (step R0 below) answers all three during normal play.

*How scene transitions work.*
- Room exits are `Tools.Level.Interactables.Door` components with `targetScene` and `targetDoor`; `SpawnFromDoor` is the only door route in `SpawnManager`. Interactive doors enter on the interact button; room edges are, as far as the code shows, doors with `autoEnter` (scene data is not in the prefab ref, so the R0 probe confirms it). Both go through the private `Door.EnterDoor()` (fade, `DOOR` input blocker, static `Door.OnDoorEnter`), then `SpawnManager.SpawnFromDoor(targetScene, targetDoor, useFade)`. The mod already patches `EnterDoor` (`DoorHelper.cs`, persistence).
- `Interactable.Locked` blocks both entry paths in `Door.OnUpdate`, but it **cannot** be used as our lock: `Interactable.OnEntityEnter` resets `Locked = !HasRequiredItem()` every time an entity enters the door's sensor.
- The block therefore belongs in a prefix on `Door.EnterDoor()`. An `autoEnter` edge calls it every frame while the player stands in its trigger, so a refused edge must also move the player back: the door's own `spawnPoint` (where players arrive through that door, always inside the room, with `exitOrientation`) is a safe place. What lies past a room edge when nothing happens is unknown (possibly no floor), so a refusal must never leave the player walking on.
- Other ways out of a room: Prie Dieu fast travel (already blocked unless every player is in the same room, by `PrieDieuRoomRestriction_Patch`, which disables the whole shrine), Miriam portals (`SpawnManager.SpawnFromMiriam`), and scripted `LevelManager.ChangeLevel` calls from cutscenes. Scripted changes are part of the story and should not be blocked.

*Answers to the earlier questions.*
- **Entry door:** no "room before" table is needed. In any room, a door whose `targetScene` is a boss scene whose `_BOSSDEAD` flag is not set is a boss entry. A boss scene with two entries from two rooms simply has an entry door in each.
- **Who is where:** `OtherPlayerManager.AllConnectedPlayers[i].CurrentScene`, the same data the Prie Dieu restriction uses.

**Proposed steps (plan only, nothing written):**
- **R0, probe (log only):** on each scene load, log whether a `BossFightManager` exists (and its `Boss` type), and every `Door` with its `targetScene`. Also log `StartBossFight` and `OnDeathBoss`. A normal play session then gives the boss-scene table and each boss's entry doors.
- **R1, entry lock:** prefix on `Door.EnterDoor()`. Online with others connected, if the target is a boss scene whose boss is alive and not every connected player is in the current room, refuse: move the player back to the door's `spawnPoint` and show a short popup ("Waiting for all players"), rate-limited.
- **R2, lock-in:** once any player is in a boss scene with the boss alive, every other door refuses for every player, except a boss entry door. Prie Dieu travel is already blocked in that state (players are in different rooms).
- **R3, release:** the lock lifts when the boss's `_BOSSDEAD` flag is set (already synced between players by `FlagStates`), at a game over (see [DEATH_SYNC.md](DEATH_SYNC.md)), or when the players who had entered the boss scene leave it (disconnect, quit to menu).

**Implemented, untested (user chose the host prompt):** entry by a host-only prompt once everyone is there, and doors refusing during a fight ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)). This replaces R1 and R2 above.

**Crisanta's second fight** (Claude's choice, open to change): the True Heart in the sword of the player whose copy runs the fight decides for everyone, so nobody ends up in another fight.

**Answers (user):**
- Confessor arenas follow the same lock (the R0 probe also has to show how they start and end).
- A boss room whose boss is dead is free: vanilla turns it into an ordinary room (the first boss's arena becomes a plain passage).
- Popup shown to a player who walks into a locked boss entry while others are elsewhere: a generic "Waiting for all players before the boss" for now (user); better wording later.
- What a downed player sees in an arena (camera on the arena, body ignored by enemies) belongs to the death plan: [DEATH_SYNC.md](DEATH_SYNC.md), boss arenas.

Related: the death plan's boss arena rule (no give-up; downed players get up when the boss dies).
