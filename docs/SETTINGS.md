# Multiplayer Configuration Settings

### Server
- These are command line arguments of `blas1mpserver`

| Setting | Description | Default |
| ------- | ----------- | :-----: |
| -p | The port to start the server on | 27051 |
| -mp | The maximum number of players to allow on the server | 10 |
| -ps | The password for players to join the server | "" |

### Client
- These settings can be modified in the 'Modding/config/Multiplayer.cfg' file

| Setting | Description | Default |
| ------- | ----------- | :-----: |
| notificationDisplaySeconds | The time that a notification will remain on screen | 4.0 |
| displayNametags | Whether or not to show a nametag for other players | true |
| displayOwnNametag | Whether or not to show a nametag for this player | true |
| showPlayersOnMap | Display map icon for other players | true |
| showOtherTeamOnMap | Display a map icon for players on a different team | false |
| enablePvP | Allow players to attack and damage each other | true |
| enableFriendlyFire | Allow players on the same team to damage each other | false |
| coopExecutions | Your hits can open executions online; off, a killing hit just kills. Untested | false |
| team | The id of the team to play on (1-10) | 1 |
| openClosedBosses | Let co-op enter boss rooms that are still kept shut because their fight is untested (now every boss except the Warden). For testing; set it for every player | false |
| syncSettings | Which types of progression will be sent & received to & from the server | All enabled |
| deathSettings.enabled | Co-op death: downed, revive and self-resurrection | true |
| deathSettings.reviveSeconds | Time to hold Interact to revive | 5 |
| deathSettings.reviveHealth | Fraction of maximum health after a revive | 0.5 |
| deathSettings.reviveHoldSeconds | How long interrupted revive progress holds | 3 |
| deathSettings.reviveDecayPerSecond | Then the fraction of the bar lost per second | 0.2 |
| deathSettings.selfResurrectCharges | Self-resurrections between world resets | 1 |
| deathSettings.giveUpSeconds | Time to hold Interact to give up | 5 |

### Client, BepInEx settings
- These are in the game folder's `BepInEx/config/Blasphemous.Multiplayer.Client.cfg`, section `General`. The file appears after the first start with the mod

| Setting | Description | Default |
| ------- | ----------- | :-----: |
| RunInBackground | Keep the game running while its window is not focused | true |
| AcceptInputInBackground | Keep reading the controller while the window is not focused, to play two copies on one PC. Keyboard and mouse are switched off while unfocused. Needs RunInBackground. Untested | false |
| AutoConnect | Connect to the last used server when the first save is loaded | false |
