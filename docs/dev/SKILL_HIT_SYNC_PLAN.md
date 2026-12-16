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

Several skill hits name another object as the attacker. These objects are pooled, so they are not children of the Penitent:

| Source | Attacker in `Hit` | Owner available |
| --- | --- | --- |
| `RangeAttackProjectile` (ranged blood projectile) | the projectile itself | `Weapon.WeaponOwner` (`Owner`) |
| `BossSpawnedAreaAttack` (area prayers summoned by `PrayerUse` through `BossAreaSummonAttack`: Debla light beam, flame pillars, divine light, stun prayer) | the spawned area itself | `WeaponOwner`, set by `BossAreaSummonAttack` with `SetOwner(EntityOwner)` |
| `ChargedAttackProjectile` | `Owner.gameObject` (the Penitent) | passes today, so a desync here has another cause |
| `RangeAttackExplosion`, `VerticalAttack`, `PenitentAttack`, `LungeAttack` | the Penitent | pass today |
| `BossInstantProjectileAttack` (multishot prayer), `GuardianPrayerAttack`, `MiriamPortalPrayerAttack` | `EntityOwner.gameObject` | not yet checked: the owner may be the summoned ally, not the Penitent |
| `PenitentShield`, `StraightProjectile`-based Verdiales balls, allied cherubs, the vertical attack landing shockwave, `CloisteredGemProjectileAttack` | not yet read | S2 finds out |

## S1: accept hits from weapons the local Penitent owns

In `TryCaptureLocalHit`, also accept the hit when the attacker (or one of its parents) has a `Weapon` component whose `WeaponOwner` is the local Penitent.

- This is a single extra check, run only on hits that the current check rejects.
- The same prefabs used by bosses and enemies have their boss or enemy as owner, so those stay excluded.
- After that, the hit travels the existing damage report path to the scene host. Nothing else changes.

**Risk:** a skill that hits the same enemy several times per cast (area ticks) sends one report per tick. That is already how a combo is reported, so the host handles it. But it is more traffic per cast than today.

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
