namespace Blasphemous.Multiplayer.Common.Enums;

/// <summary>A player's co-op death state (docs/devdocs/architecture/DEATH.md).</summary>
public enum PlayerLifeState
{
    // Not in a level (main menu, or not reported yet): never counts for a game over.
    Absent = 0,
    Alive = 1,
    // Body on the map, waiting for a revive.
    Downed = 2,
    // Gave up or fell with no self-resurrection charge left: waits on the death screen.
    Stuck = 3,
}

/// <summary>First byte of a PlayerLife packet.</summary>
public enum LifeOp
{
    // Client: state, in-boss-fight. Server: state of the named player.
    State = 0,
    // Client: percent, target name. Server (to the target): percent.
    ReviveProgress = 1,
    // Client: target name (the hold is complete). Server (to the target): get up.
    Revive = 2,
    // Client: a Prie Dieu was used. Server (to the others): world rest.
    Rest = 3,
    // Server only: every player is down, die as in vanilla.
    GameOver = 4,
    // Client (host only): scene, door of the boss room to enter. Server: go in.
    BossEntry = 5,
    // Server only: the named player is the host.
    Host = 6,
    // Client: scene, x, y where a boss cutscene started. Server (to the others): gather there.
    Gather = 7,
}
