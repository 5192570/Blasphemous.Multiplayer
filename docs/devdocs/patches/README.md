# Drafted patches (not applied)

Code drafts waiting for the user's go-ahead. Apply with `git apply <file>`; delete the file once it is applied or rejected.

| Patch | What | State |
| --- | --- | --- |
| [handover_stop_validated.patch](handover_stop_validated.patch) | Hand-over leftovers ([../BACKLOG.md](../BACKLOG.md)): call vanilla `StopMovement()` when a follower copy is promoted to authority (cross crawler, firethrower, Nun, Reek, Runner, shield maiden), as `911c10d` did for the boomerang thrower. | Compile-checked when drafted, never run in game. Drafted on an older base: every hunk still applies except the shield maiden's (its handler changed with the parry core port `3f85819`), which must be redone by hand. |
