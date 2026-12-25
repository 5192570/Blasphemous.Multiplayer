namespace Blasphemous.Multiplayer.Client
{
    [System.Serializable]
    public class Config
    {
        public float notificationDisplaySeconds;
        public bool displayNametags;
        public bool displayOwnNametag;
        public bool showPlayersOnMap;
        public bool showOtherTeamOnMap;
        public bool enablePvP;
        public bool enableFriendlyFire;
        public bool runInBackground;
        public bool openClosedBosses;
        public bool coopExecutions;
        public SyncSettings syncSettings;
        public DeathSettings deathSettings;

        // Default config
        public Config()
        {
            notificationDisplaySeconds = 4f;
            displayNametags = true;
            displayOwnNametag = true;
            showPlayersOnMap = true;
            showOtherTeamOnMap = false;
            enablePvP = true;
            enableFriendlyFire = false;
            runInBackground = false;
            openClosedBosses = false;
            coopExecutions = false;
            syncSettings = new SyncSettings();
            deathSettings = new DeathSettings();
        }

        [System.Serializable]
        public class DeathSettings
        {
            public bool enabled;
            public float reviveSeconds;
            public float reviveHealth;
            public float reviveHoldSeconds;
            public float reviveDecayPerSecond;
            public int selfResurrectCharges;
            public float giveUpSeconds;

            // Default co-op death settings
            public DeathSettings()
            {
                enabled = true;
                reviveSeconds = 5f;
                reviveHealth = 0.5f;
                reviveHoldSeconds = 3f;
                reviveDecayPerSecond = 0.2f;
                selfResurrectCharges = 1;
                giveUpSeconds = 5f;
            }
        }

        [System.Serializable]
        public class SyncSettings
        {
            public bool inventoryItems;
            public bool playerStats;
            public bool swordSkills;
            public bool worldState; // Split into further sections maybe
            public bool mapCells;

            // Default sync settings
            public SyncSettings()
            {
                inventoryItems = true;
                playerStats = true;
                swordSkills = true;
                worldState = true;
                mapCells = true;
            }
        }
    }
}
