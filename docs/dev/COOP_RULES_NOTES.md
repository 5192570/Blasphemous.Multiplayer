# Co-op rules: notes

**Status:** notes from the user, not planned in detail and not implemented. Each item gets an investigation and a plan before code.

## 1. Prie Dieu world reset needs everyone in the same room

**Wanted:** a Prie Dieu rest (which resets the world for everyone) is allowed only when every connected player is in the same room. Make this a config toggle; **restricted** is the default.

**What the code does today:**
- `ProgressSync/Helpers/PersistentObjects/PrieDieuHelper.cs` (`PrieDieuRoomRestriction_Patch`) already hides and blocks the Prie Dieu prompt unless every connected player's `CurrentScene` equals the local scene.
- The reset message (`WorldReset`) is then relayed by the server only to players in the same scene.

**But in play:** the user remembers a reset working while the players were in different prayer rooms. This may predate the restriction, so retest first. If it still happens, check:
- whether `CurrentScene` of the other player is stale or empty in that case (the check would then pass wrongly);
- whether each player kneeling at their own shrine counts as a reset for both.

Collect logs of both players while it happens.

**Then:** add the config toggle (restricted by default). When unrestricted, the reset should still reach every player, wherever they are. That is a server relay change, since today it only reaches the same scene.

## 2. Entering a boss room with several players

**Problem:** boss fights start when one player enters the boss scene. With several players, the others may be elsewhere, and a player wandering off during the fight can desync it.

**Wanted:**
1. The transition into the boss room stays **locked** until every player is in the room just before it.
2. Once a player has entered the boss room, every other room/scene transition is turned off for all players, except the one into the boss room. Nobody can wander off and cause desync.

**To investigate:**
- How the game marks a boss scene and its entry door (level config, boss fight triggers, `UIController` boss health).
- How scene transitions can be blocked per door.
- What "the room before" is when a boss scene has more than one entry.
- When the lock lifts: boss dead, everyone dead (game over, see [DEATH_SYNC_PLAN.md](DEATH_SYNC_PLAN.md)), or a disconnect.

Related: the death plan's boss arena rule (no give-up; downed players get up when the boss dies).
