# Enemies

One page per synced enemy class (same layout: [_TEMPLATE.md](_TEMPLATE.md)). Shared mechanisms are in [../architecture/ENEMY_SYNC.md](../architecture/ENEMY_SYNC.md); enemies not yet synced are in [CANDIDATES.md](CANDIDATES.md).

## Status

All 34 debug spawn targets are synced and spawn offline and online (user). "Validated" means the user saw it work in multiplayer.

| Page | Spawn targets | Combat | Parry | Status | Open (see [../TESTING.md](../TESTING.md)) |
| --- | --- | --- | --- | --- | --- |
| [Acolyte](acolyte.md) | `acolyte`, `acolyteb` | R X / H X | core | Validated; parry core validated for `acolyte` | `acolyteb` parry, log item, reach checks |
| [Axe roller](axeroller.md) | `axeroller` | X | — | Validated | — |
| [Bell ghost](bellghost.md) | `bellghost` | — | — | Synced in game (user); shot direction fixed since | [../TESTING.md](../TESTING.md) G.2, G.4 |
| [Warden of the Silent Sorrow](elderbrother.md) (boss) | — | — | — | Beaten in co-op (user) | [../TESTING.md](../TESTING.md) W.0 to W.3 |
| [Ten Piedad](pietymonster.md) (boss) | — | — | — | Untested; doors shut by default | [../TESTING.md](../TESTING.md) P.1 to P.7 |
| [Tres Angustias](tresangustias.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Our Lady of the Charred Visage](burntface.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Perpetva](perpetua.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Esdras, of the Anointed Legion](esdras.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Melquiades, the Exhumed Archbishop](bejeweledsaint.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Exposito, Scion of Abjuration](wickerwurm.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Quirce, Returned by the Flames](quirce.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Crisanta of the Wrapped Agony](crisanta.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [His Holiness Escribar](pontiffoldman.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [The Last Son of the Miracle](pontiffgiant.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Amanecidas and Laudes](amanecidas.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Isidora, Voice of the Dead](isidora.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Sierpes](snake.md) (boss) | — | — | — | Untested; entrance shut by default | [../TESTING.md](../TESTING.md) N.0 to N.17 |
| [Bell carrier](bellcarrier.md) | `bellcarrier` | front guard | — | Validated | wall crash retest |
| [Bishop](bishop.md) | `bishop` | X | — | Validated | — |
| [Boomerang thrower](rangedboomerang.md) | `rangedboomerang`, `rangedboomerangb` | — / X | — | Validated | EV22 killing hit online |
| [Coward trapper](cowardtrapper.md) | `cowardtrapper` | — | — | Validated | — |
| [Crawlers](waxcrawler.md) | `waxcrawler`, `mudcrawler`, `sewercrawler` | — | — | Validated | host-approach regression |
| [Cross crawler](crosscrawler.md) | `crosscrawler` | H X | — | Validated | — |
| [Drowned corpse](drownedcorpse.md) | `drownedcorpse` | — | — | Validated | run-start lag (deferred) |
| [Firethrower](firethrower.md) | `firethrower` | — | — | Validated | — |
| [Flagellant](newflagellant.md) | `flagellant`, `newflagellant` | R X | core | Validated; parry core partly | B21 items, reach checks |
| [Flagellant B](flagellantb.md) | `flagellantb` | R X | core | Validated | guest leaves mid-chase, reach checks |
| [Fool](fool.md) | `fool` | — | — | Validated | — |
| [Head thrower](headthrower.md) | `headthrower`, `headthrowerexploding` | — | — | Validated | — |
| [Jar thrower](jarthrower.md) | `jarthrower` | — | — | Validated | — |
| [Jumper](jumper.md) | `jumper`, `jumperb` | — | — | Validated | — |
| [Legionary](legionary.md) | `legionary` | R G | core | Validated | two-person items |
| [Menina](menina.md) | `menina` | X | — | Validated | hand-over (authored Menina) |
| [Nun](nun.md) | `nun` | X | — | Validated | — |
| [Reek](reek.md) | `reek` | — | — | Validated | — |
| [Patrolling flyers, cherub cages](patrollingflyer.md) | none (authored only) | — | — | Cherub cages synced in game (user); flyers untested | [../TESTING.md](../TESTING.md) C.2 to C.4 |
| [Big Reek spawner](reekleader.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) RL.1 to RL.4 |
| [Chain-pulling nun](cauldronnun.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) CN.1, CN.2 |
| [Swimmer](swimmer.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) SW.1 to SW.3 |
| [Wall enemies](wallenemy.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) WE.1 to WE.3 |
| [Bell ringer](chimeringer.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) CR.1 |
| [Floating ladies](floatinglady.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) FL.1 to FL.3 |
| [Shooting processioner](processioner.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) SP.1 to SP.3 |
| [Ghost knight](ghostknight.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) GK.1 to GK.3 |
| [Flying portrait](flyingportrait.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) FP.1 to FP.3 |
| [Golden corpse](goldencorpse.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) GC.1 to GC.2 |
| [Lance angel](lanceangel.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) LA.1 to LA.3 |
| [Chained angel](chainedangel.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) CA.1 to CA.2 |
| [Homing turret](homingturret.md) | none (authored only) | — | — | Untested | [../TESTING.md](../TESTING.md) HT.1 to HT.2 |
| [Roller](roller.md) | `roller` | X | — | Validated | shot start lag (deferred) |
| [Runner](runner.md) | `runner` | X | — | Validated | — |
| [Shield maiden](shieldmaiden.md) | `shieldmaiden` | R G X | core | Validated | two-person items |
| [Stone thrower](stoners.md) | `stoners` | — | — | Validated | — |
| [Vicious dasher](viciousdasher.md) | `viciousdasher` | R X | core | Validated | two-person items |
| [Walking tomb](walkingtomb.md) | `walkingtomb` | G X | — | Validated | — |
| [Zealot (WheelCarrier)](wheelcarrier.md) | `wheelcarrier` | R X | own | Validated, execution synced | death blink |

Cross-cutting open items (hand-over leftovers, the authority player's death, smoothness): [../BACKLOG.md](../BACKLOG.md).

## Legend

From the prefabs' `IsExecutable` and the decompiled classes; not all observed in game.

- **R**: reacts to a parry; the riposte opens it up. Without R, a parry just bounces you back.
- **H**: its attack is Heavy. A parry turns a heavy hit into a guard slide and never opens a riposte (vanilla `Penitent.Damage`), so its R is never reached. User-observed on `crosscrawler` and `acolyteb`.
- **G**: guards ordinary hits on one side (prefab `Guard`): the front for the legionary and the shield maiden, the back for the walking tomb.
- **X**: executable: a lethal heavy hit, a charged attack or lunge landing while it attacks, a stun hit, or a triggered riposte stuns it for the finisher. Online, every synced X enemy has execution disabled (the killing hit kills) unless the player turned `coopExecutions` on (untested), except the WheelCarrier.
- **Parry**: `core` = the shared two-way core ([../architecture/PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md)); `own` = its own code.
