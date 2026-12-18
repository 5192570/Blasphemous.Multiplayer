# Drowned corpse (`DrownedCorpse`)

| | |
| --- | --- |
| Spawn targets | `drownedcorpse` (`DrownedCorpse` / `EN203`) |
| Handler | `DrownedCorpseEnemySyncHandler.cs` |
| Status | Validated (user, B15) |
| Combat | — |
| Parry | none |
| Execution | not executable |
| Reach rule | no |

## Vanilla

It cannot die: `DrownedCorpse.Damage` never calls `TakeDamage` (a hit only makes it sink), so no damage report, hit cue or death exists for it; its HP label (500/9999) is cosmetic. `DrownedCorpseBehaviour`: sleep 8–16 s, wake on sight within `ActivationDistance` and 2 units of height, straight charge, sink on losing the target, a wall, a ledge or a hit. The animator runs on `VANISH`/`RUN` bools and a `DAMAGE` trigger; clip events toggle the damage area and a random helmet. `DrownedCorpseAttack` hits only while `Behaviour.IsChasing`.

## Sync design

- **Authority:** runs the behaviour.
- **Followers:** behaviour, its `StateMachine` and the controller off; snapshots followed (facing also mirrors the damage area, as vanilla `SetColliderScale`); SpecialState bits: 0 `VANISH`, 1 `RUN`, 2 authority in Damage (raises `DAMAGE` and the flash once), 3 `IsChasing` (held so the follower's run hurts its own Penitent). The clips then play with their events.
- **A guest's hit** sinks the guest's copy (vanilla) and is reported through `ReportCombatStateChange` with state 1 ("sunk by a hit"); the host runs `Behaviour.Damage()` unless already sinking. The guest keeps its sunk state until the host's SpecialState shows `VANISH`, at most 1.5 s.
- Not synced: the random helmet (cosmetic).

## Open

- **Deferred** (smoothness work): a 100–300 ms run-start lag on the guest's screen. `[CorpseDiag]` timings (now off) showed the wind-up on both copies, then the idle-loop phase plus the usual snapshot delay while it accelerates from rest; it ends together with the host's copy.

## History

- `1efea4d`, `67f09e1` (B15): rising, run, sinking, the guest's hits and its run hurting the guest all sync. The first test's missing run damage on the guest was fixed with bit 3.
