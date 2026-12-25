# Walking tomb (`WalkingTomb`)

| | |
| --- | --- |
| Spawn targets | `walkingtomb` (`WalkingTomb_King` / `EV21`) |
| Handler | `WalkingTombEnemySyncHandler.cs` |
| Status | Validated (user), guard included (A1) |
| Combat | G X (guards its back) |
| Parry | none |
| Execution | disabled online by default; opt-in window untested ([PARRY_AND_EXECUTION.md](../architecture/PARRY_AND_EXECUTION.md#execution-window-enemyexecutionsynccs)) |
| Reach rule | no |

## Vanilla

No tree: a `StateMachine` with Walk (patrol, turn at walls and ledges) and Attack (target in front, in the vision cone and within `MinAttackDistance`; the `ATTACK` bool is held while that holds). It patrols rather than chases. Its back is guarded (prefab `Guard` = `Back`), set in `WalkingTombBehaviour.OnStart` via `IsGuarding`. `WalkingTomb.OnPlayerSpawn` re-enables the behaviour.

## Sync design

- **Authority:** `Enemy.Target` is the committed nearest player and the vision cone sees puppets, so remote players trigger attacks.
- **Followers:** behaviour and state machine off (a postfix on `OnPlayerSpawn` re-applies the role), position and facing from snapshots, the `ATTACK` bool mirrored as SpecialState; the follower's own clip fires `AnimationEvent_Attack`, whose weapon hits its local Penitent.
- **Guard:** resolves on the attacker's copy (a guarded hit changes no life, so nothing is reported), so every copy must guard; the handler sets `IsGuarding` on attach (followers never run `OnStart`).
- Flash on hits, `DEATH` played once.

## History

- `5952464` (A1): the guest could damage it from behind; fixed by setting `IsGuarding` on attach.
