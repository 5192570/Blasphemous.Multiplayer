# Warden of the Silent Sorrow (boss, `ElderBrother`)

**Status:** synced. Fought and beaten in co-op (user, 25 December): movement, health, death and the open room afterwards match. The shared intro is newer and **untested**. First boss. Arena zone `D17Z01`.

## Vanilla
- The scene script plays the intro (`ElderBrotherIntroDummy`), which calls `IntroJump`; a tree then repeats `LaunchRandomAction` while the boss is available.
- **Jump slam:** 0.65 s wind-up, then `BossJumpAttack.Use` toward the local Penitent (plus its velocity). Hits in the air and at the landing.
- **Ground smash:** wind-up, then two `BossAreaSummonAttack`s in a line toward the facing side.

## Co-op
- Identity `BOSS|ElderBrother` (`BossSyncIdentity`): no spawn point needed. HP, hits and death use the shared enemy path.
- The authority picks actions and sends wind-up and launch/smash as prop events (op 0, index = sequence * 8 + kind). No protocol change.
- Followers refuse `LaunchAction`, replay the events with the vanilla attacks (damage to their own player) and hold their snapshot position during the intro and jumps.
- The jump aims at the authority's committed (nearest) player.
- Each client plays the intro from its own scene script. When one starts a cutscene in a live boss room, the others are moved to the same spot so theirs starts too (`LifeOp.Gather`, all boss rooms; untested).

## Known limits
- Entry is through the host's prompt once everyone is there ([../architecture/DEATH.md](../architecture/DEATH.md#boss-rooms-user)).
- A player who enters mid-fight plays the intro until the authority's next action.
- Its death missed the slow motion of the black-and-white finish once (user, killed with cheat damage). The original has no execution here.
- If the authority dies, the hand-over happens only when it leaves the room ([../BACKLOG.md](../BACKLOG.md#open-issues)).

## Logs
`[BossSync] Sent kind=...` (authority), `[BossSync] Replaying kind=...` (follower). Kinds: 1 jump wind-up, 2 jump, 3/4 smash wind-up, 5/6 smash (right/left).
