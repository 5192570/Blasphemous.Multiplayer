# Developer documentation

Start here. Player-facing docs (`../README.md`, `../SETTINGS.md`, `../PVP_BALANCING.md`) are separate.

## Reading order for a new session

1. [HANDOFF.md](HANDOFF.md): where work stands and what comes next (one page).
2. [RULES.md](RULES.md): working agreements with the user, design intent, hard rules.
3. [TESTING.md](TESTING.md): the open test items.
4. The topic you are working on, from the map below.

## Map

| Document | What it holds |
| --- | --- |
| [HANDOFF.md](HANDOFF.md) | Current state and next steps. Replaced each session, never appended. |
| [RULES.md](RULES.md) | Working agreements, design intent and triage, hard rules, policies (vanilla quirks, debug tools). |
| [TESTING.md](TESTING.md) | How to test, the **open** test items (by ID), what to send back. Passed items move to the enemy or topic page. |
| [patches/](patches/README.md) | Drafted code patches waiting for a go-ahead. |
| [BACKLOG.md](BACKLOG.md) | Known open issues, deferred work, diagnostics to remove before a release. |
| [architecture/ENEMY_SYNC.md](architecture/ENEMY_SYNC.md) | How enemy sync works: authority, snapshots, targeting, perception, shared helpers, adding an enemy. |
| [architecture/BOSS_REPLAY.md](architecture/BOSS_REPLAY.md) | How bosses are synced: attack replay, shared random numbers, reactions, adding a boss. |
| [architecture/PARRY_AND_EXECUTION.md](architecture/PARRY_AND_EXECUTION.md) | The shared parry core, the execution stage plan and its decisions. |
| [architecture/PROTOCOL.md](architecture/PROTOCOL.md) | Protocol version, message types, version history. |
| [architecture/WORLD_SYNC.md](architecture/WORLD_SYNC.md) | Breakables, Prie Dieu world reset and its room restriction. |
| [architecture/DEATH.md](architecture/DEATH.md) | Player death online: downed, revive, self-resurrection, game over. |
| [architecture/DEBUG_TOOLS.md](architecture/DEBUG_TOOLS.md) | `spawn` and `dbg` commands, the debug spawner, multiplayer debug spawns. |
| [enemies/README.md](enemies/README.md) | Status table of every synced enemy, one page per enemy, candidates not yet synced. |
| [plans/DEATH_SYNC.md](plans/DEATH_SYNC.md) | The agreed rules for player death online. |
| [plans/COOP_RULES.md](plans/COOP_RULES.md) | Prie Dieu rule, boss room entry lock. Notes and plan. |
| [plans/SKILL_HITS.md](plans/SKILL_HITS.md) | Penitent skills that only damage on the caster's game. Plan. |
| [investigations/](investigations/README.md) | Long bug hunts kept as evidence (WheelCarrier execution chain and riposte desync, Wax perception), plus raw logs. Historical. |

## Documentation conventions

Follow these so each fact has one home and nothing is written twice.

- **One fact, one place.** Per-enemy behaviour, quirks and history go in that enemy's page. Shared mechanisms go in `architecture/`. Other pages link instead of repeating.
- **Status words** (use exactly these):
  - **Validated (user)**: the user saw it work in game. Never write this without the user's report.
  - **Partly validated**: list what passed and what is open.
  - **Implemented, untested**: in code, not yet seen in game.
  - **Plan**: agreed or proposed, not in code.
  - **Vanilla, not fixing**: the game does the same offline; recorded so nobody hunts it again.
  - **Deferred**: known, accepted for now (say why).
- **Evidence over guesses.** Say where a claim comes from: decompiled code, prefab export, log, dump, or user report. Mark inferences as such.
- **Commits** are cited by short hash in backticks (`75352ad`). Tests are cited by ID (B25).
- **When a test passes:** tick it in TESTING.md, then move the result into the enemy or topic page (History section) and delete the item from TESTING.md at the next tidy.
- **When an enemy is added:** copy [enemies/_TEMPLATE.md](enemies/_TEMPLATE.md), add its row to [enemies/README.md](enemies/README.md), add its test block to TESTING.md.
- **HANDOFF.md** stays one page: state, next steps, nothing else.

## Code map

| Area | Files (under `Blasphemous.Multiplayer.Client/`) |
| --- | --- |
| Enemy sync core | `ProgressSync/EnemySyncManager.cs` (handler table), `EnemySync.cs`, `EnemySyncHandler.cs`, `EnemyDeathSyncManager.cs` |
| Enemy adapters | `ProgressSync/*EnemySyncHandler.cs` (one per enemy class) |
| Shared enemy helpers | `EnemySyncGuards.cs`, `EnemySyncSharedPatches.cs`, `EnemyRemotePerception.cs`, `PenitentFootprint.cs`, `EnemyReach.cs`, `EnemyParrySync.cs`, `EnemyShotTracker.cs`, `EnemyPropSync.cs` |
| Debug tools | `SpawnCommand.cs`, `DebugCheatCommand.cs`, `ProgressSync/DebugEnemySpawner.cs`, `DebugEnemyRegistry.cs`, `EnemyPrefabCatalog.cs`, `EnemyHpDebugDisplay.cs` (HP labels, on by default) |
| Diagnostics | `ProgressSync/EnemyDiagnostics.cs` (switches), probes listed in [BACKLOG.md](BACKLOG.md#diagnostics-to-remove-before-a-release) |
| World | `ProgressSync/BreakableSyncManager.cs`, `WorldResetManager.cs`, `ProgressSync/Helpers/PersistentObjects/PrieDieuHelper.cs` |
| Server | `Blasphemous.Multiplayer.Server/`: `SceneAuthorityManager.cs` picks each scene's authority |
| Protocol | `Blasphemous.Multiplayer.Common/Protocol.cs`, `Enums/NetworkType.cs` |

## Building

Build the **solution**, not the client project alone; the post-build copy uses `$(SolutionDir)`:

```bash
dotnet build Blasphemous.Multiplayer.sln -c Debug
```

The client's post-build step copies the mod into `DevFolder` (default `C:\Program Files (x86)\Steam\steamapps\common\Blasphemous\Modding\`) and skips that copy, with a message, when the folder does not exist. Override it with `-p:DevFolder=...` or a `DevFolder` environment variable; quote paths with spaces and end them with `/`. It always writes `publish/BlasClient/` and `publish/BlasClient.zip` (plugin plus `resources/`, never loader files) and refreshes `resources/data/Blasphemous.Multiplayer.Common.dll`, a tracked file, so `git status` shows it changed after a build. Packages come from nuget.org and `nuget.bepinex.dev` (`NuGet.Config`); cloud sandboxes may not reach the latter.

On Linux (.NET 8 SDK), client and linux-x64 server from one commit, as CI does (`.github/workflows/build.yml`):

```bash
dotnet build Blasphemous.Multiplayer.sln -c Release "-p:DevFolder=/mnt/garage/Games/Steam Library Linux/steamapps/common/Blasphemous/Modding/"
dotnet publish Blasphemous.Multiplayer.Server/Blasphemous.Multiplayer.Server.csproj -c Release -r linux-x64 -o publish/BlasServer-linux-x64
```

Results: `publish/BlasClient.zip` and `publish/BlasServer-linux-x64/blas1mpserver` (also zipped as `publish/BlasServer-linux-x64.zip`). Run the server with `./blas1mpserver -p 27051`.

After a client build, run the access checker ([`tools/access-check/check.sh`](../../tools/access-check/check.sh), usage below). It prints `ACCESS` lines for direct calls to members that were not public in the original game: those throw at runtime and need reflection. It checks **methods only**: a private **field** read compiles and then throws `FieldAccessException` at runtime (this broke the old flagellant once, `49ceabe`). Read private fields through `AccessTools.FieldRefAccess`, held in a nested class touched only from guarded code.

```bash
pip install dnfile
BLAS_DECOMPILED=<decompiled>/Blasphemous tools/access-check/check.sh Blasphemous.Multiplayer.Client/bin/Release/BlasClient.dll
```

Known harmless output: `ACCESS: UNKNOWN` for `HeadThrowerBehaviour get_SpawnedHeadAmount`, `Entity get_EntityDamageArea` and `StateMachine get_GetCurrentState`.

## Tooling and references

- Decompiled game code: [`EKQRCalamity/Assemblies-Unity-Games`](https://github.com/EKQRCalamity/Assemblies-Unity-Games/tree/main/Blasphemous), `Blasphemous/` directory. A sparse, shallow clone is enough. Verify game API names there before coding. NodeCanvas (`Assembly-CSharp-firstpass`) has metadata only: its method bodies are stubs.
- Prefab reference: private repo `5192570/BlasphemousPrefabRef` (text-only AssetRipper export). Read its `ENEMY_INDEX.md` first (prefab, ID, class, behaviour graph, animator and shared building blocks for all 74 entity prefabs), then the YAML. Reading it for names and values is fine; **never copy its contents into this public repo**.
- `[SharedDiagMerged]` log lines relay the peer's log: deduplicate by session and source sequence, and segment by session and epoch, before counting. Logs may be trimmed; a missing line is not proof of absence.
- [`BrandenEK/Blasphemous.DebugMod`](https://github.com/BrandenEK/Blasphemous.DebugMod): scene/position display, hitboxes, noclip, free camera. Multiplayer compatibility unverified.

## History of this folder

Rebuilt from the old `docs/dev/` folder, which repeated facts across HANDOFF, ENEMY_SYNC, the test checklist and the parry plan. The old folder is intact at commit `76db7a7` (removed in `3e46a12`). The old test checklist's full passed-test lines are in its git history before `0bb4b29`.

Earlier sessions ran on hash-named `arena/*` branches (snapshots, not places to continue). Pull requests [#4](https://github.com/5192570/Blasphemous.Multiplayer/pull/4) (enemy sync handler refactor) and [#5](https://github.com/5192570/Blasphemous.Multiplayer/pull/5) (handoff) are merged into `main`; [#6](https://github.com/5192570/Blasphemous.Multiplayer/pull/6) (offline debug spawner) was continued on `claude/exciting-babbage-t7cn3q` and merged as [#7](https://github.com/5192570/Blasphemous.Multiplayer/pull/7). Later work is on `claude/project-thread-*` branches; [HANDOFF.md](HANDOFF.md) says which is current.

`MIGRATION.md` (the December 2026 move to a new workspace) was removed once the move was done; it is in git history.
