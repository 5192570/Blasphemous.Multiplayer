# Blasphemous Multiplayer (co-op fork)

Online co-op for Blasphemous 1. This fork of [BrandenEK/Blasphemous.Multiplayer](https://github.com/BrandenEK/Blasphemous.Multiplayer) adds shared enemies, boss fights and co-op death on top of the original mod's shared progression.

**It is a work in progress.** Much of it has not been seen in a real game yet. The list below says which is which.

## What works

| Feature | State |
| --- | --- |
| See other players around Cvstodia | From the original mod |
| Shared items, stats, sword skills, map and world progress | From the original mod |
| PvP (sword attacks; of the prayers only Debla does damage) | From the original mod |
| Shared enemies: the same position, attacks, health and death for everyone | 27 entries of the [enemy table](devdocs/enemies/README.md) tested in game |
| The other regular enemies found in the game's levels | Built; only the bell ghost and the cherub cages have been seen working |
| First boss (Warden of the Silent Sorrow) | Beaten in co-op. Its shared intro is newer and **untested** |
| Ten Piedad and every later boss | Built, **untested**. Their entrances stay shut in co-op unless you [open them](SETTINGS.md) |
| Co-op death: downed, revive, giving up, game over | Tested in game; some later fixes are not |
| Co-op executions | Built, **untested**, off by default |

The Confessor arenas are not shut, and are untested too. The boss rush and the final fight against the High Wills are not synced. Menus and popups do not pause the game while you play together.

Compatible with the randomizer (use the same seed and settings).

## Requirements

- Blasphemous 1
- [Modding API](https://github.com/BrandenEK/Blasphemous.ModdingAPI) and [Cheat Console](https://github.com/BrandenEK/Blasphemous.CheatConsole), installed with the [Blasphemous Modding Installer](https://github.com/BrandenEK/Blasphemous.Modding.Installer) (Windows) or [blasmodcli](https://github.com/salamint/blasmodcli) (Linux)

The "Multiplayer" mod offered by the installer is the **original** one, not this fork. Remove it before installing this one.

## Installation

This fork has no downloads yet, so [build it from source](devdocs/README.md#building). Then:

1. Close the game.
2. Unzip `publish/BlasClient.zip` into the game's `Modding` folder (it adds to `plugins`, `data` and `localization`).

Every player and the server must come from the same build. A mismatch in protocol version will not connect.

## Playing

Back up your saves and start in a new save slot, because the mod shares progress between players.

1. On the host machine, start the server and leave it open: `blas1mpserver -p 27051` (`blas1mpserver.exe` on Windows). Options are listed in [SETTINGS.md](SETTINGS.md#server).
2. Start the game and load a save.
3. In the connection menu, enter:
   - **Server IP:** `localhost` if the server is on your computer, otherwise the host's address
   - **Player name:** different for each player
   - **Password:** empty unless the server has one
   - **Team number:** the same for players on your side

The host should connect first: the player connected longest starts boss fights.

### Same local network

Find the host's address with `ipconfig` (Windows) or `hostname -I` (Linux). If others cannot connect, allow TCP port 27051 through the host's firewall.

### Over the internet

Either [forward the port](https://nordvpn.com/blog/open-ports-on-router/) on the host's router and share the public IP address, or have everyone join one VPN ([ZeroTier](https://www.zerotier.com/), [Hamachi](https://vpn.net/) or [Radmin](https://www.radmin-vpn.com/)).

### Two copies on one Linux PC

For testing alone with two controllers, see [TESTING.md](devdocs/TESTING.md#setup).

## Reporting a problem

Say what you did and what each player saw, and attach both players' `BepInEx/LogOutput.log` before starting the game again (it is overwritten at each start).

## Configuration

See [SETTINGS.md](SETTINGS.md).

## Credits

***- Original mod, programming and design -*** <br>
[@BrandenEK](https://github.com/BrandenEK), [@EltonZhang777](https://github.com/EltonZhang777)

***- Translations -*** <br>
[@ConanCimmerio](https://github.com/ConanCimmerio), [@EltonZhang777](https://github.com/EltonZhang777), [@RocherBrockas](https://github.com/RocherBrockas)

***- Co-op fork -*** <br>
[@5192570](https://github.com/5192570)
