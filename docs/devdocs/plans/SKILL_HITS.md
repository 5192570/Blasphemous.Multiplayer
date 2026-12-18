# Penitent skill hits: sync plan

**Status:** plan only, not implemented. Agreed scope: S1 and S2. S3 is noted for later.

## Problem

Some Penitent skills (projectiles, prayers, ground waves) only deal damage on the game of the player who used them. They are also invisible on the other player's screen. The enemy's HP then differs between the two games.

## Game facts (decompiled source)

The guest's hits on synced enemies are reported to the scene host by `EnemyDeathSyncManager.TryCaptureLocalHit`. It accepts a hit only when the attacker is the local Penitent or one of its children:

```csharp
if (attacker == null || (attacker != Core.Logic.Penitent.gameObject && !attacker.transform.IsChildOf(playerTransform)))
    return false;
```

Several skill hits name another object as the attacker. These objects are pooled or instantiated at the cast, so they are not children of the Penitent. The prayer attack components themselves sit in the Penitent's `PrayerUse` (fields `multishotPrayer`, `lightBeamPrayer`, `flamePillarsPrayer`, `divineLightPrayer`, `stuntPrayer`, `crawlerBallsPrayer`, `shieldPrayer`, `cherubPrayer`), so their `EntityOwner` is the Penitent. What matters is what each puts in `Hit.AttackingEntity`.

Code reading of every source (not yet confirmed in game; S2 confirms):

| Source | Attacker in `Hit` | Passes today? | What S1 can use |
| --- | --- | --- | --- |
| Sword, `VerticalAttack` (landing hit included), `LungeAttack`, `RangeAttackExplosion` | the Penitent | yes | — |
| `ChargedAttackProjectile` | `Owner.gameObject` (the Penitent) | yes | — (a desync seen with it has another cause) |
| `BossInstantProjectileAttack`: the multishot prayer, and the multishot relic effect (`PenitentMultishotEffect` shoots through the same component) | `EntityOwner.gameObject` = the Penitent | yes | — |
| `RangeAttackProjectile` (ranged blood projectile) | the projectile | no | `Weapon.WeaponOwner` (`Owner`) is the Penitent |
| `BossSpawnedAreaAttack` (`lightBeamPrayer`, `flamePillarsPrayer`, `divineLightPrayer`, `stuntPrayer`, through `BossAreaSummonAttack`) | the spawned area | no | `WeaponOwner`, set with `SetOwner(EntityOwner)` |
| `PenitentShield` (`shieldPrayer` → `ShieldSystemPrayer`, pooled shield system) | the shield | no | `WeaponOwner`, set to the Penitent by `PenitentShieldSystem.SetShieldsOwner` |
| `StraightProjectile` from `BossStraightProjectileAttack.Shoot`: `crawlerBallsPrayer` (balls that travel along the ground) and `CloisteredGemProjectileAttack` (a bead effect) | the projectile (`ProjectileWeapon.AttackingEntity` defaults to itself; `Shoot` never calls `SetOwner`) | no | **nothing**: `Weapon.WeaponOwner` is set in `Awake` to the nearest parent `Entity`, which is the projectile itself (`Projectile : Entity`) |
| Allied cherubs (`cherubPrayer` → `AlliedCherubPrayer`, pooled system) | the cherub (`EnemyAttack.ContactHit` uses `EntityOwner`) | no | **nothing**: the cherub is its own owner |
| Ghost guardian (`PrayerGhostGuardian`, `Object.Instantiate`) | the guardian (`GuardianPrayerAttack`) | no | **nothing** |
| Miriam portal prayer (`PrayerMiriam`, `Object.Instantiate`) | the portal (`MiriamPortalPrayerAttack`) | no | **nothing** |

The ground quake/wave seen in testing is most likely one of the rows marked "no"; the S2 probe names it.

## S1: accept hits from objects the local Penitent made

Two checks, run only on hits that the current check rejects:

1. **Weapon owner:** the attacker (or a parent) has a `Weapon` whose `WeaponOwner` is the local Penitent. Covers the blood projectile, the summoned areas and the shield. The same prefabs used by bosses and enemies have their boss or enemy as owner, so those stay excluded.
2. **Spawn registry:** the rows with nothing to use need the spawn itself. Postfixes on the spawn points, only when the spawning component's owner is the local Penitent, remember the spawned root object: `BossStraightProjectileAttack.Shoot` (returns the projectile), `AlliedCherubPrayer.InstantiateCherubs`, `PrayerGhostGuardian.InstantiateGuardian`, `PrayerMiriam.InstantiatePortal`. A hit whose attacker is a registered root or below one is accepted. Pooled objects are reused, so an entry is dropped when its object is disabled (or replaced at the next spawn); it must never outlive the cast.

After that, the hit travels the existing damage report path to the scene host. Nothing else changes.

**Risk:** a skill that hits the same enemy several times per cast (area ticks) sends one report per tick. That is already how a combo is reported, so the host handles it. But it is more traffic per cast than today. The registry adds a small set lookup per rejected hit only.

## S2: probe every skill hit once

Add an opt-in diagnostic switch. While it is on, every hit on a synced enemy logs:
- the attacker's object name and type;
- its `Weapon` owner, if any;
- whether `TryCaptureLocalHit` accepted it.

Use each skill and prayer once on an enemy, offline is enough. The log names every source that S1 still misses, including the ground quake/wave seen in testing. The probe stays off by default and is removed once the list is complete, as with earlier probes.

## S3 (later): show other players' skills

Show the other player's projectiles and prayer effects as visuals with no hitbox. Today only Debla is shown (`OtherPlayerAttackScript.DisplayDebla`, started from `PrayerUse_Patch`); it is the template. This is per-skill work and comes after S1/S2 so the list of skills is known.

## Not in scope

PvP damage between players from skills (`PvP/AttackManager`) is a separate system and is not changed here.
