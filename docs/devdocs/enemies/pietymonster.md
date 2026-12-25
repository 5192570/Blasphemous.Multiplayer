# Ten Piedad (boss, `PietyMonster`)

**Status:** synced, **untested in game**. Second boss. Arena `D01Z04S18`, flag `D01Z06S01_BOSSDEAD`. Its doors stay shut unless `openClosedBosses` is set ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).

Code: `PietyMonsterEnemySyncHandler.cs`, `PietyThornSync.cs`.

## Vanilla (decompiled code, prefab export)
- Tree: a player in the box in front (about 23 units ahead, 1.4 behind) is chased; nobody there means it turns around. A player at its feet is attacked: stomp (45%) or claw (55%).
- After two stomps, a player 6 or more units away is spat at: 3, 2 or 1 thorns as its life falls (75% and 50%). A thorn that lands grows a bush, which hurts on contact and can be cut down.
- Falling below 80%, 60%, 40%, 20% and 5% life changes its phase, which starts a ground smash. The threshold code reads `Life.MissingRatio`, which is the life left, not the life lost.
- Clip events raise the roots: either under the player one after another, or in a row to both sides.

## Co-op
- Identity `BOSS|PietyMonster`. HP, hits and death use the shared enemy path. No new message: attacks are `EnemyPropEvent` op 0, index = sequence * 32 + (16 if facing left) + kind.
- The authority runs the vanilla tree against its committed player (3 s commitment). The "player in front" check answers for that player; anyone at its feet triggers an attack.
- A follower's tree is stopped as soon as the room starts it (remembered for a hand-over). It walks and turns from snapshots and plays each attack when the authority's animator enters it, so the clip hits its own player.
- Roots and thorns are placed one by one by the authority. A follower's own clip events for them are skipped.
- A thorn and its bush share one number; breaking either is announced with op 1.
- Life thresholds only start a smash on the authority. A follower keeps the phase (music).

## Known limits
- Each copy counts a bush's life itself: the first to cut it down removes it for everyone.
- A player who joins mid-fight does not see the bushes already there.
- Roots and thorns start later on a follower by the network delay.

## Logs
`[BossSync] Piety sent kind=...` (authority), `[BossSync] Piety replaying kind=...` (follower). Kinds: 1 stomp, 2 claw, 3 smash, 4 stands up, 5/6 spit starts/ends, 7 root, 8 thorn. `dbg enemies` shows the tree and its flags.
