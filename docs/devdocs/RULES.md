# Rules

Standing agreements with the user, the design intent, and the hard rules learned the hard way. Read before changing code.

## Working agreements

- **One step at a time.** No over-engineering. Discuss consequential changes before coding ("answer me first before you plan another coding"). Few-line fixes are fine without asking.
- **Never call something tested** unless the user saw that exact case in game. Write "untested" otherwise.
- **Evidence, not guesses.** Investigate with decompiled code, the prefab export, logs and `dbg enemies` dumps. When stuck, add evidence (a dump field, a log line) rather than trying another guess.
- **Budget.** The user's time and usage are limited: bundle related changes into one build, avoid separate builds for small follow-ups, keep test rounds short.
- **Delegation** (user). Judge a task before spawning a thread for it and pick a model that fits. Prefer agy (Antigravity on the user's PC, generous quota) for self-contained work: `gemini-pro-orchestrator` for initial planning, everyday models for the rest, `gemini-4-neon-medium` at most for hard tasks. It cannot see the chat or this repository's checkout (only the ClaudeHome folder), so give it full context, send nothing private, and review its result before committing.
- **The guest may run on weak hardware** (the earlier test guest was a low-power VM). Avoid per-frame work on followers; cache, throttle, or run on the authority only.
- **Assets.** Keep extracted game assets out of this public repository. Load prefabs from the installed game at runtime. The private prefab repo is read-only reference.
- **GitHub.** No pull requests unless asked. The user relays reviews from another assistant (CGPT) in chat; both reviewers share one GitHub account, so do not infer authorship from it.
- **Edits.** Avoid simultaneous edits to the same file (parallel edits have lost work before). Post Markdown PR bodies from a file, to avoid shell backtick substitution.

## Design intent

**The native feeling of playing real co-op together** (user). Each player fights their own local copy of every enemy: their hits, parries and the enemy's attacks on their own body resolve on their own machine at once, as in single player. The scene authority referees what everyone must agree on (HP, death, staggers, when an attack starts) and drives the AI. It is not one host streaming its game to the others.

The trade-off is accepted: the other player's screen may lag or rubber-band a little, like a large monster in older Monster Hunter games, as long as both copies follow the same script.

### Triage

| Kind | Example | Priority |
| --- | --- | --- |
| **Cosmetic** | the other screen looks slightly off | low, fix when cheap |
| **Outcome** | someone takes or deals different damage | fix when it is more than rare lag |
| **Script broken** | an enemy stops following its script for one player: never wakes, stands idle, misses attacks | fix |

Keep this model. No broad sync redesign, speculative tier hierarchies or capability registries without a demonstrated need.

## Policies

- **Vanilla quirks.** When the same thing happens offline, record it on the enemy's page as **Vanilla, not fixing**, with the evidence, so nobody hunts it again.
- **Co-op exceptions to vanilla.** Change vanilla behaviour only where co-op turns it into a stall or an exploit. Precedent: the reach rule (a ground enemy that sees a player it cannot reach goes for one it can; user: "It is better in coop. It avoids cheesing when it's going to be a known exploit."). Apply the same rule to future similar enemies.
- **Debug tools stay in releases** (user): `spawn`, `dbg immortal`, `dbg enemies` and the AI descriptions help players report new bugs. Only noisy logs and probes are removed before a release ([BACKLOG.md](BACKLOG.md#diagnostics-to-remove-before-a-release)). Keep that list current when adding one.
- **Bosses** (user, 25 December): a boss whose sync is missing or untested stays shut in co-op until a live test ([architecture/DEATH.md](architecture/DEATH.md#boss-rooms-user)). Other scripted enemies are not synced.

## Hard rules

Do **not**:

- reintroduce timeout-based mirror auto-recovery;
- call native `Parry` / `Execution` / `Alive` on a non-owner;
- patch the `Execution.OnUse` iterator;
- trigger every animator that declares `USED`.

Why: [investigations/WHEELCARRIER_EXECUTION_CHAIN.md](investigations/WHEELCARRIER_EXECUTION_CHAIN.md). Also: `WheelCarrierVisualProbe.DescribeClip` is used by presentation cleanup and must not be disabled along with the visual logger.

Code-level rules:

- **Private fields:** never read an originally private field directly (it compiles against the publicized libs, then throws `FieldAccessException`). Use `AccessTools.FieldRefAccess` in a nested holder class, touched only from guarded code, so a failed lookup cannot break the whole handler.
- **Patches that run inside an enemy's AI** wrap their work in `try/catch` and disable themselves after an error, logging once: an exception there stops the behaviour tree with `Graph Error: 'Infinite Loop'` every frame.
- **Death presentation** stays per adapter and is never generalised (death *transport* is generic).
- **One row in `HandlerTypes`** enables tracking, HP, damage and death transport together. Propose a gate change first if a movement-only stage is wanted. Do not mass-register by class name.
