# Developer documentation

Start here. Player-facing docs (`../README.md`, `../SETTINGS.md`, `../PVP_BALANCING.md`) are separate and unchanged.

## Map

| Document | Purpose | Status |
| --- | --- | --- |
| [HANDOFF.md](HANDOFF.md) | Where work stands right now and what comes next. Read first each session. | Current |
| [ENEMY_SYNC.md](ENEMY_SYNC.md) | Enemy sync architecture, validated behaviour, open issues and hard rules. | Current |
| [MULTIPLAYER_TEST_CHECKLIST.md](MULTIPLAYER_TEST_CHECKLIST.md) | Pending multiplayer tests for enemies implemented but not yet tested, with what to look for. | Current |
| [PARRY_EXECUTION_SYNC_PLAN.md](PARRY_EXECUTION_SYNC_PLAN.md) | Plan to sync parry and execution for every enemy that can be parried, generalising the WheelCarrier's model. | Plan, not implemented |
| [SKILL_HIT_SYNC_PLAN.md](SKILL_HIT_SYNC_PLAN.md) | Why some Penitent skills only deal damage on the caster's game, and the plan to report those hits. | Plan, not implemented |
| [DEATH_SYNC_PLAN.md](DEATH_SYNC_PLAN.md) | Player death online: downed state, revive, self-resurrection, shared game over. | Plan agreed, not implemented |
| [COOP_RULES_NOTES.md](COOP_RULES_NOTES.md) | User notes: Prie Dieu world reset only with everyone in the same room; boss room entry and lock. | Notes, not planned |
| [DEBUG_ENEMY_SPAWNING.md](DEBUG_ENEMY_SPAWNING.md) | The offline `spawn` debug commands: usage, design, test evidence, plan. | Current |
| [DEBUG_SPAWN_SYNC_DESIGN.md](DEBUG_SPAWN_SYNC_DESIGN.md) | Syncing debug-spawned enemies in multiplayer: design, as-implemented notes, test plan. | Implemented, user-validated |
| [investigations/WHEELCARRIER_EXECUTION_CHAIN.md](investigations/WHEELCARRIER_EXECUTION_CHAIN.md) | WheelCarrier call surface and riposte → execution → death chain; why native calls must not run on observers. | Reference (still accurate for the "do not" rules) |
| [investigations/WHEELCARRIER_RIPOSTE_DESYNC.md](investigations/WHEELCARRIER_RIPOSTE_DESYNC.md) | Original riposte desync diagnosis and fixes. | Historical |
| [investigations/WAX_PERCEPTION.md](investigations/WAX_PERCEPTION.md) | WaxCrawler follower-perception bug hunt. | Historical (resolved; see ENEMY_SYNC.md) |
| [logs/](logs/) | P1/P2 diagnostic logs captured after the prefab/culling fix. | Raw evidence |

Investigation documents record what was true when they were written. Where they disagree with current code or the "Current" documents above, the code and current documents win.

## Code map

| Area | Files (under `Blasphemous.Multiplayer.Client/`) |
| --- | --- |
| Enemy sync | `ProgressSync/EnemySyncManager.cs`, `EnemySync.cs`, `EnemySyncHandler.cs`, `*EnemySyncHandler.cs`, `EnemyRemotePerception.cs`, `EnemyDeathSyncManager.cs` |
| Debug spawning | `SpawnCommand.cs`, `ProgressSync/DebugEnemySpawner.cs`, `ProgressSync/EnemyPrefabCatalog.cs`, `ProgressSync/EnemyPrefabProbe.cs` |
| Diagnostics (opt-in) | `ProgressSync/EnemyDiagnostics.cs` (switches), `EnemyTierProbe.cs`, `WheelCarrierVisualProbe.cs`, `Players/PenitentVisibilityProbe.cs`, `EnemyHpDebugDisplay.cs` (on by default) |
| Decor breakables | `ProgressSync/BreakableSyncManager.cs` (live relay of `BreakableObject` breaks to the same scene) |
| Server | `Blasphemous.Multiplayer.Server/` — `SceneAuthorityManager.cs` decides scene host |

## Building

Build the **solution**, not the client project alone; the post-build copy uses `$(SolutionDir)`:

```bash
dotnet build Blasphemous.Multiplayer.sln -c Debug
```

Output is copied to `C:\Program Files (x86)\Steam\steamapps\common\Blasphemous\Modding\` (`DevFolder` in the client `.csproj`). Packages come from nuget.org and `nuget.bepinex.dev` (`NuGet.Config`); cloud sandboxes may not reach the latter, so they can only run syntax checks.

## Working agreements

- One step at a time, no over-engineering. Discuss consequential changes before coding.
- Never call a feature tested unless the user validated that exact case in game.
- The user relays messages to/from CGPT in chat; do not relay through PRs unless asked. Both reviewers share one GitHub account, so do not infer authorship from it.
- Avoid simultaneous edits to the same file (parallel edits have lost work before). Post Markdown PR bodies from a file to avoid shell backtick substitution.
- Keep extracted game assets out of this public repository. Load prefabs from the installed game at runtime.

## Tooling and references

- Decompiled game code: [`EKQRCalamity/Assemblies-Unity-Games`](https://github.com/EKQRCalamity/Assemblies-Unity-Games/tree/main/Blasphemous), `Blasphemous/` directory. A sparse, shallow clone of that directory is enough. Verify game API names there before coding.
- Prefab reference: private repo `5192570/BlasphemousPrefabRef` (text-only AssetRipper export). Read its `ENEMY_INDEX.md` first — prefab, ID, class, behaviour graph, animator and shared building blocks for all 74 entity prefabs — then the YAML for details. Never copy its contents into this public repo.
- `[SharedDiagMerged]` log entries relay the same events from the peer: deduplicate by session/source sequence and segment by session/epoch before counting. Logs may be trimmed; a missing line is not proof of absence.
- [`BrandenEK/Blasphemous.DebugMod`](https://github.com/BrandenEK/Blasphemous.DebugMod) offers scene/position display, hitboxes, noclip and free camera (handy for picking spawn coordinates); its multiplayer compatibility is unverified. No original debug room is documented.

## History

Earlier sessions ran on hash-named `arena/*` branches; those are snapshots, not places to continue work. PR #4 (enemy sync handler refactor) and PR #5 (handoff) are merged into `main`. PR #6 (offline debug spawner) was continued on `claude/exciting-babbage-t7cn3q`.
