# Crawlers (`WaxCrawler`: wax, mud and sewer crawlers)

| | |
| --- | --- |
| Spawn targets | `waxcrawler` (`WaxCrawler` / `EN06`), `mudcrawler` (`MudCrawler` / `EV08`), `sewercrawler` (`SewerCrawler` / `EV12`) |
| Handler | `WaxCrawlerEnemySyncHandler.cs` |
| Status | Validated (user): emergence cycles, movement, HP, attacks, death, both directions; guest-first wake (`c2334d6`) |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

- One class and one graph (`WaxCrawlerBT`) for all three prefabs; they differ only in data: damage element (Mud `Contact`, Wax `Fire`, Sewer `Normal`), contact damage (Sewer 8, others 4), Mud's attack-area layer, animator controller, per-ID stats.
- Starts hidden (sprite off, animator speed 0). The wake branch listens on the **hearing** sensor (Penitent-tagged `TriggerStay`), turns toward the player, then `Rise()`. It crawls, attacks, submerges after losing the player and re-emerges.
- Animator: `Appear → Crawling`, `Crawling → Disappear` on `HIDE`; `Disappear` has no exit.
- Kinematic Rigidbody2D: `SetPositionAtStart` raycasts only 5 units down and snaps to that floor (also its `Origin`).
- Traps: `WaxCrawlerBehaviour.StopMovement/Damage/Attack` and `WaxCrawler.EnemyAttack/EnemyFloorChecker/EnemyBumper` throw `NotImplementedException`. Only the base `StopBehaviour()`, the animator inyector and `Enemy.Target` are safe.

## Sync design

- **Authority:** runs the tree. Remote perception: `PlayerSeen` is computed from the real Penitent plus every puppet tested against the sensor (`EnemyRemotePerception`). The handler wakes it on hearing **or** sight and turns it toward that player first, like vanilla (`c2334d6`).
- **Followers:** AI dormant, posed from snapshots. SpecialState: 0 hidden, 1 emerged, 2 submerging. Transitions replay the vanilla Appear/Hide entries so the follower's own state behaviours run the collider and `Asleep()` side effects; it enters `Disappear` by state name (`Animator.Play("Disappear", 0, 0f)`), not by the `HIDE` trigger.
- `AlwaysAnimate` was first forced here (`eaa3f5e`): `CullCompletely` froze the authority's crawlers off screen.
- `dbg enemies` prints facing, targets, tree flags and each sensor's box with who is inside.

## Vanilla quirks (not fixing)

- Floating at authored points with no `Floor` collider below (the mud is not on `BlockLayerMask`): designer-placed, they simply stay there.

## Open

- **Regression:** the host's own approach still wakes them as before (after `c2334d6`). See [../TESTING.md](../TESTING.md).
- Dropped by the user: HP-label drift while submerged. Do not investigate.

## History

- Follower perception bug hunt: [../investigations/WAX_PERCEPTION.md](../investigations/WAX_PERCEPTION.md) (resolved).
- First mud crawler test (user): emergence on both players, repeated cycles, submerging with the host watching or away. The guest *damaging* a mud crawler was not itemised then. Sharing `WaxCrawlerBT` alone does not prove every variant works; each variant was spawned and checked offline (debug spawner step 2).
- `c2334d6`: a crawler facing away from a guest stayed asleep until the host came near (dump: facing=Right, seen=False, heard=False, guest on its left). The handler drove `Rise()` from the visual sensor only and never turned. Now hearing or sight, and it turns first. Passed (user): guest reaches a two-crawler pool first, both turn, rise and crawl to the guest on both screens.
- Debug spawn: placed on the floor found below (the spawner's 30-unit search, so the native 5-unit snap lands on the same floor); validated in `D01Z01S02`.
