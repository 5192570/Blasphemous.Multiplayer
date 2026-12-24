# Migration to a Claude Desktop project (December 2026)

Everything a fresh assistant needs to pick this work up on the user's own PC. Read this once, then [HANDOFF.md](HANDOFF.md) and [RULES.md](RULES.md). Delete this page once the new project runs.

## Where things are

| What | Where |
| --- | --- |
| Mod repo | `5192570/Blasphemous.Multiplayer` (public), branch `claude/exciting-babbage-t7cn3q` (all current work; `main` is behind). Latest commit: see `git log`. |
| Prefab reference | `5192570/BlasphemousPrefabRef` (**private**, text-only AssetRipper export). Read `ENEMY_INDEX.md` first. Reading names and values is fine; never copy its contents into the public repo. |
| Decompiled game code | [`EKQRCalamity/Assemblies-Unity-Games`](https://github.com/EKQRCalamity/Assemblies-Unity-Games/tree/main/Blasphemous), `Blasphemous/` folder. A sparse, shallow clone is enough: `git clone --depth 1 --filter=blob:none --sparse https://github.com/EKQRCalamity/Assemblies-Unity-Games`, then `git sparse-checkout set Blasphemous`. |
| Game (user's PC) | Native Linux build at `/mnt/garage/Games/Steam Library Linux/steamapps/common/Blasphemous` (spaces, NTFS). BepInEx 5.4.23.4 for Linux via `start_blas1_modded.sh`. Player 2 runs from its own folder. Details: [TESTING.md](TESTING.md#setup). |
| Game logs | Each copy's `BepInEx/LogOutput.log` (ask the user for the exact player 2 folder). |
| Drafted patches | [patches/](patches/README.md) |
| Access checker | [`tools/access-check/`](../../tools/access-check/check.sh) |

## What changes with a local project

- **Real builds.** The user's PC reaches `nuget.bepinex.dev`, so the real solution builds (commands in [README.md](README.md#building)). The cloud sessions used a scratch harness with stub BepInEx assemblies because that host was blocked; it is not needed any more and was not kept.
- **Access check after each client build.** GameLibs is publicized: calling a member that was private in the real game compiles, then throws at runtime. Run `BLAS_DECOMPILED=<decompiled>/Blasphemous tools/access-check/check.sh Blasphemous.Multiplayer.Client/bin/Release/BlasClient.dll` (needs `pip install dnfile`). Known harmless output: `ACCESS: UNKNOWN` for `HeadThrowerBehaviour get_SpawnedHeadAmount`, `Entity get_EntityDamageArea`, `StateMachine get_GetCurrentState`. It checks methods and properties only: read private **fields** through `AccessTools.FieldRefAccess` in a nested holder class.
- **Direct file access.** Logs, configs and the game folder can be read directly instead of pasted. Ask before writing anything in the game folders.
- **Subthreads.** Fine for independent read-only work (decompiled code reading, prefab lookups, log analysis). Keep code edits in one thread at a time: parallel edits to one file lost work before ([RULES.md](RULES.md)).
- **No container limits.** The cloud-only rules (scratchpad paths, proxy, pushing before the container is reclaimed) no longer apply. Committing and pushing to the branch is still the way work is kept and shared.

## The user and how we work (summary; full list in RULES.md)

- The assistant persona is **Airi**, set in the user's own preferences (calm, efficient maid AI; calls the user "Master"). Nothing about it is stored in the repo beyond this line.
- One step at a time. Discuss consequential changes before coding; few-line fixes are fine. Never call something tested unless the user saw it work in game. Evidence over guesses.
- The user's testing time is limited: bundle changes into fewer builds, and say what each build needs tested.
- No pull requests unless asked. Commit footers and no model names in commits (see the assistant's own instructions).

## Picking up

State at migration: `4ea234a` added `AcceptInputInBackground` and the portable client build, both untested in game. First steps are T2 and T3 in [TESTING.md](TESTING.md), then B25 and the two-player items. Suggested first message in the new project:

> Continue from `docs/devdocs/MIGRATION.md` and `HANDOFF.md` on `claude/exciting-babbage-t7cn3q`.
