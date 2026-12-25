
namespace Blasphemous.Multiplayer.Common.Enums;

public enum NetworkType
{
    Position = 0,
    Animation = 1,
    Direction = 2,
    EnterScene = 3,
    LeaveScene = 4,
    Skin = 5,
    Team = 6,
    Connection = 7,
    Intro = 8,
    Progress = 9,
    Attack = 10,
    Effect = 11,
    Ping = 12,
    WorldReset = 13,
    EnemyDeath = 14,
    EnemyHealth = 15,
    EnemyHit = 16,
    EnemyPosition = 17,
    PlayerImpact = 18,
    EnemyAttack = 19,
    DiagnosticControl = 20,
    DiagnosticBatch = 21,
    SceneAuthority = 22,
    EnemyDamageReport = 23,
    EnemyStateReport = 24,
    EnemyExecutionStarted = 25,
    // Debug enemy spawn/clear, coordinated by the server (op byte: 0 = spawn, 1 = clear).
    EnemyDebugSpawn = 26,
    // A decor BreakableObject (sign, hanged corpse...) was broken in the sender's scene.
    BreakableBroken = 27,
    // The scene host's head thrower spawned a chasing head; guests create the same head under its ID.
    EnemyHeadSpawn = 28,
    // An object an enemy dropped (op byte: 0 = spawned, host only; 1 = broken, any player), by owner and index.
    EnemyPropEvent = 29,
    // Co-op death: life states, revive and game over (first payload byte is a LifeOp).
    PlayerLife = 30,
    // Server to a new player: how often each enemy has died this session, so its enemies count on from there.
    EnemyDeathCounts = 31,
    // The scene host tells a player who enters its scene which enemies are alive and which are dead.
    EnemyRoster = 32,
}
