namespace Blasphemous.Multiplayer.Common;

public static class Protocol
{
    // Maybe use this instead of two separate ones
    public const int VERSION = 18;

    /// <summary>
    /// The default ip used by client and server
    /// </summary>
    public const string DEFAULT_IP = "localhost";

    /// <summary>
    /// The default port used by client and server
    /// </summary>
    public const int DEFAULT_PORT = 27051;

    /// <summary>
    /// Highest value of the enemy snapshot's per-family special-state byte that senders,
    /// the server relay and receivers accept. Jumper jump phases use 0-5.
    /// </summary>
    public const byte MAX_ENEMY_SPECIAL_STATE = 7;
}
