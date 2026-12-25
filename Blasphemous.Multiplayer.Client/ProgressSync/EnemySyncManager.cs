using System;
using System.Collections.Generic;
using Blasphemous.ModdingAPI;
using Blasphemous.Multiplayer.Client.Network;
using Gameplay.GameControllers.Entities;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>Discovers supported enemy instances and attaches their handler plus shared sync component.</summary>
internal static class EnemySyncManager
{
    /// <summary>
    /// The sync gate: enemy type -> handler (adapter) type. This table is the only
    /// place that decides which enemies are synced.
    ///
    /// Player tracking (authority target selection in <see cref="EnemySync"/>),
    /// position/health snapshots and damage reconciliation are already generic:
    /// they operate on the base <see cref="Enemy"/>/<see cref="EnemySyncHandler"/>
    /// surface and gate only on <see cref="Supports"/>. Adding a row therefore
    /// opens tracking and health
    /// sync for that enemy as soon as its adapter supplies the per-enemy verbs
    /// (authority on/off, walk, hit reaction).
    ///
    /// A row also opens death *transport* (authority commit, generation/revision
    /// bookkeeping, remote-death application in <see cref="EnemyDeathSyncManager"/>),
    /// which is likewise generic. Death *presentation* is not: it stays behind the
    /// adapter's <see cref="EnemySyncHandler.ApplyDeath"/> (vanilla Death() exists
    /// only on concrete behaviour types), so a new row must not be added until that
    /// enemy's death has been verified. Boss/scripted (T4) enemies stay out.
    ///
    /// To sync a new enemy: write its thin adapter, then add one row here.
    /// </summary>
    private static readonly Dictionary<Type, Type> HandlerTypes = new Dictionary<Type, Type>
    {
        { typeof(Gameplay.GameControllers.Enemies.Fool.Fool), typeof(FoolEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Enemies.WheelCarrier.WheelCarrier), typeof(WheelCarrierEnemySyncHandler) },
        // First boss (Warden of the Silent Sorrow): identified by BossSyncIdentity, not a spawn point.
        { typeof(Gameplay.GameControllers.Bosses.ElderBrother.ElderBrother), typeof(ElderBrotherEnemySyncHandler) },
        // Second boss (Ten Piedad): attacks, roots and thorns relayed as prop events.
        { typeof(Gameplay.GameControllers.Bosses.PietyMonster.PietyMonster), typeof(PietyMonsterEnemySyncHandler) },
        // The later bosses replay the host's attacks (BossReplayHandler, architecture/BOSS_REPLAY.md).
        { typeof(Gameplay.GameControllers.Bosses.TresAngustias.TresAngustiasMaster), typeof(TresAngustiasEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.BurntFace.BurntFace), typeof(BurntFaceEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Perpetua.Perpetua), typeof(PerpetuaEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.EcclesiaBros.Esdras.Esdras), typeof(EsdrasEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.BejeweledSaint.BejeweledSaintHead), typeof(BejeweledSaintEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.BlindBaby.WickerWurm), typeof(WickerWurmEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.Quirce.Quirce), typeof(QuirceEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.Crisanta.Crisanta), typeof(CrisantaEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.PontiffOldman.PontiffOldman), typeof(PontiffOldmanEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.PontiffGiant.PontiffGiant), typeof(PontiffGiantEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.Amanecidas.Amanecidas), typeof(AmanecidasEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.Isidora.Isidora), typeof(IsidoraEnemySyncHandler) },
        { typeof(Gameplay.GameControllers.Bosses.Snake.Snake), typeof(SnakeEnemySyncHandler) },
        // Floating wraith (BellGhostVariant_B, EV03): fade as SpecialState, shots replayed per copy.
        { typeof(Gameplay.GameControllers.Enemies.BellGhost.BellGhost), typeof(BellGhostEnemySyncHandler) },
        // WaxCrawler also backs the mud crawler prefab variants (MudCrawlerAudio).
        { typeof(Gameplay.GameControllers.Enemies.WaxCrawler.WaxCrawler), typeof(WaxCrawlerEnemySyncHandler) },
        // Stone thrower (Stoners prefab, EN05): stationary, rise + rock throws.
        { typeof(Gameplay.GameControllers.Enemies.Stoners.Stoners), typeof(StonersEnemySyncHandler) },
        // Cross crawler (CrossCrawler prefab, EN13): walk/attack/death; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.CrossCrawler.CrossCrawler), typeof(CrossCrawlerEnemySyncHandler) },
        // Acolyte (Acolyte/AcolyteVariant_B prefabs): walk/attack/hurt/death; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Acolyte.Acolyte), typeof(AcolyteEnemySyncHandler) },
        // Jumper (both jumper prefabs): physics jumps; followers take the jump phase as SpecialState.
        { typeof(Gameplay.GameControllers.Enemies.Jumper.Jumper), typeof(JumperEnemySyncHandler) },
        // WalkingTomb: patrol state machine, guarded from behind; followers mirror the ATTACK bool as SpecialState.
        { typeof(Gameplay.GameControllers.Enemies.WalkingTomb.WalkingTomb), typeof(WalkingTombEnemySyncHandler) },
        // Runner: chase/idle state machine; followers mirror run, scream and turn-around as SpecialState.
        { typeof(Gameplay.GameControllers.Enemies.Runner.Runner), typeof(RunnerEnemySyncHandler) },
        // Reek (ExplodingEnemy): Fool-like walker; dies by exploding; off-camera despawn skipped online.
        { typeof(Gameplay.GameControllers.Enemies.ExplodingEnemy.ExplodingEnemy), typeof(ReekEnemySyncHandler) },
        // Nun (EN12): cross-crawler shape (walk/turn/attack/death); chase follows the live target.
        { typeof(Gameplay.GameControllers.Enemies.Nun.Nun), typeof(NunEnemySyncHandler) },
        // Shield maiden (EN24): animator-driven front guard; parry stagger mirrored as SpecialState.
        { typeof(Gameplay.GameControllers.Enemies.ShieldMaiden.ShieldMaiden), typeof(ShieldMaidenEnemySyncHandler) },
        // Bishop (EN14): hearing/sight wake (puppets driven), CHASING bool, TURN clip, hurt; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Bishop.Bishop), typeof(BishopEnemySyncHandler) },
        // Firethrower (EN21): charge and fire as SpecialState; each copy's own fire burns its local player.
        { typeof(Gameplay.GameControllers.Enemies.Firethrower.Firethrower), typeof(FirethrowerEnemySyncHandler) },
        // Boomerang thrower (EN17, EV22): throws replayed; each copy's boomerang aims locally and hits its local player.
        { typeof(Gameplay.GameControllers.Enemies.RangedBoomerang.RangedBoomerang), typeof(RangedBoomerangEnemySyncHandler) },
        // Head thrower (EN09, both prefabs): life/hits/death synced; only the host spawns heads, guests copy them.
        { typeof(Gameplay.GameControllers.Enemies.HeadThrower.HeadThrower), typeof(HeadThrowerEnemySyncHandler) },
        // Its chasing and exploding heads: IDs from the host's spawn announcement; guests follow snapshots.
        { typeof(Gameplay.GameControllers.Enemies.ChasingHead.ChasingHead), typeof(ChasingHeadEnemySyncHandler) },
        // Jar thrower (EN32): animator state as SpecialState, jar throws relayed, jump curve on the authority only.
        { typeof(Gameplay.GameControllers.Enemies.JarThrower.JarThrower), typeof(JarThrowerEnemySyncHandler) },
        // Coward trapper (EN29): flees from the target dropping traps; animator state as SpecialState, traps relayed.
        { typeof(Gameplay.GameControllers.Enemies.CowardTrapper.CowardTrapper), typeof(CowardTrapperEnemySyncHandler) },
        // Drowned corpse (EN203, cannot die): VANISH/RUN/Damage as SpecialState, guest hits reported as combat state.
        { typeof(Gameplay.GameControllers.Enemies.DrownedCorpse.DrownedCorpse), typeof(DrownedCorpseEnemySyncHandler) },
        // Bell carrier (EN03): animator state as SpecialState; puppets sensed and in line on the authority.
        { typeof(Gameplay.GameControllers.Enemies.BellCarrier.BellCarrier), typeof(BellCarrierEnemySyncHandler) },
        // Roller (EN20): rolling as SpecialState, shots relayed; puppets sensed; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Roller.Roller), typeof(RollerEnemySyncHandler) },
        // Axe roller (EN201): rolling and hurt as SpecialState, axe throws relayed and re-aimed; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Roller.AxeRoller), typeof(AxeRollerEnemySyncHandler) },
        // Vicious dasher (EN26): dash wind-up, lunge, attack loop and parry as SpecialState; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.ViciousDasher.ViciousDasher), typeof(ViciousDasherEnemySyncHandler) },
        // Flagellant (EN01, Flagellant and NewFlagellant prefabs): walk/run, heavy and fast attacks, parry and falling as SpecialState; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.NewFlagellant.NewFlagellant), typeof(NewFlagellantEnemySyncHandler) },
        // Older flagellant (FlagellantVariant_B, EV01): Acolyte-shaped tree, puppets sensed; chase/airborne/parry as SpecialState; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Flagellant.Flagellant), typeof(FlagellantEnemySyncHandler) },
        // Menina (EN15; the class also backs Isabel EV26, LionHead EV19 and the prison Menina): steps and smash as SpecialState, puppets sensed; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Menina.Menina), typeof(MeninaEnemySyncHandler) },
        // Legionary (EN34, both prefabs): animator state and action counter as SpecialState, two-way parry; execution disabled online.
        { typeof(Gameplay.GameControllers.Enemies.Legionary.Legionary), typeof(LegionaryEnemySyncHandler) },
        // Bell ringer (EV13): rings relayed so every copy's traps fire together.
        { typeof(Gameplay.GameControllers.Enemies.ChimeRinger.ChimeRinger), typeof(ChimeRingerEnemySyncHandler) },
        // Floating ladies (MeltedLady EN27, InkLady EV18): teleport state mirrored, attacks replayed.
        { typeof(Gameplay.GameControllers.Enemies.MeltedLady.FloatingLady), typeof(FloatingLadyEnemySyncHandler) },
        // Shooting processioner (EN16, EV23): pacing by snapshots, shots replayed.
        { typeof(Gameplay.GameControllers.Enemies.Processioner.ShooterProcessioner), typeof(ShooterProcessionerEnemySyncHandler) },
        // Ghost knight: visibility and lunge mirrored from the authority.
        { typeof(Gameplay.GameControllers.Enemies.GhostKnight.GhostKnight), typeof(GhostKnightEnemySyncHandler) },
        // Flying portrait: authority also senses puppets; attacks relayed, execution off.
        { typeof(Gameplay.GameControllers.Enemies.FlyingPortrait.FlyingPortrait), typeof(FlyingPortraitEnemySyncHandler) },
        // Golden corpses: cannot die; follower hits are sent to the authority.
        { typeof(Gameplay.GameControllers.Enemies.GoldenCorpse.GoldenCorpse), typeof(GoldenCorpseEnemySyncHandler) },
        // Lance angels: dashes relayed.
        { typeof(Gameplay.GameControllers.Enemies.LanceAngel.LanceAngel), typeof(LanceAngelEnemySyncHandler) },
        // Chained angels: lunges relayed and aimed per copy.
        { typeof(Gameplay.GameControllers.Enemies.ChainedAngel.ChainedAngel), typeof(ChainedAngelEnemySyncHandler) },
        // Homing turrets: aimed at the chosen player; charge mirrored.
        { typeof(Gameplay.GameControllers.Enemies.HomingTurret.HomingTurret), typeof(HomingTurretEnemySyncHandler) },
        // Swimmers (EN28): surface, swim and leap mirrored from the authority.
        { typeof(Gameplay.GameControllers.Enemies.Swimmer.Swimmer), typeof(SwimmerEnemySyncHandler) },
        // Wall enemies (melee, ranged, snow): the authority also senses puppets and relays attacks.
        { typeof(Gameplay.GameControllers.Enemies.WallEnemy.WallEnemy), typeof(WallEnemySyncHandler) },
        // Chain-pulling nun (EV14): pulls relayed so every copy's cauldron traps fire together.
        { typeof(Gameplay.GameControllers.Enemies.CauldronNun.CauldronNun), typeof(CauldronNunEnemySyncHandler) },
        // Big Reek spawner (EN18): only the authority summons; each Reek is announced under a shared ID.
        { typeof(Gameplay.GameControllers.Enemies.ReekLeader.ReekLeader), typeof(ReekLeaderEnemySyncHandler) },
        // Patrolling flyers: cherub cages (EV09), small and cannon flyers (EV17, EV29); patrol phase as SpecialState.
        { typeof(Gameplay.GameControllers.Enemies.PatrollingFlyingEnemy.PatrollingFlyingEnemy), typeof(PatrollingFlyingEnemySyncHandler) },
    };

    internal static void Initialize()
    {
        Entity.Started -= OnEntityStarted;
        Entity.Started += OnEntityStarted;
        EnemyTierProbe.Initialize();
    }

    internal static void AttachExisting()
    {
        foreach (Entity entity in Entity.LivingEntities) Attach(entity);
        EnemyTierProbe.DescribeExisting();
    }

    /// <summary>The death counts changed under enemies that already stand in the room.</summary>
    internal static void RefreshIdentities()
    {
        foreach (Entity entity in Entity.LivingEntities)
        {
            EnemySync sync = entity == null ? null : entity.GetComponent<EnemySync>();
            if (sync != null) sync.RefreshIdentity();
        }
    }

    private static void OnEntityStarted(Entity entity) => Attach(entity);

    internal static bool IsConnected =>
        Main.Multiplayer != null && Main.Multiplayer.NetworkManager != null && Main.Multiplayer.NetworkManager.IsConnected;

    internal static bool Supports(Enemy enemy)
    {
        return TryGetHandlerType(enemy, out Type _);
    }

    private static bool TryGetHandlerType(Enemy enemy, out Type handlerType)
    {
        handlerType = null;
        if (enemy == null) return false;
        foreach (KeyValuePair<Type, Type> entry in HandlerTypes)
        {
            // IsInstanceOfType preserves the previous `is` checks, subclass included.
            if (entry.Key.IsInstanceOfType(enemy))
            {
                handlerType = entry.Value;
                return true;
            }
        }
        return false;
    }

    internal static bool TryGetHandler(Enemy enemy, out EnemySyncHandler handler)
    {
        handler = null;
        if (enemy == null) return false;
        handler = enemy.GetComponent<EnemySyncHandler>();
        return handler != null;
    }

    internal static void Attach(Enemy enemy)
    {
        if (enemy == null || enemy.Status.Dead) return;
        bool addedHandler = false;
        EnemySyncHandler handler = enemy.GetComponent<EnemySyncHandler>();
        if (handler == null)
        {
            if (!TryGetHandlerType(enemy, out Type handlerType)) return;
            handler = enemy.gameObject.AddComponent(handlerType) as EnemySyncHandler;
            if (handler == null) return;
            addedHandler = true;
        }

        handler.Attach(enemy);
        EnemySync sync = enemy.GetComponent<EnemySync>();
        bool addedSync = sync == null;
        if (sync == null) sync = enemy.gameObject.AddComponent<EnemySync>();
        sync.Attach(handler);

        if (addedHandler || addedSync)
        {
            bool hasIdentity = EnemyDeathSyncManager.TryGetSyncIdentity(enemy, out string scene, out string spawn, out int generation);
            SharedDiagnosticLogger.Info($"[EnemySyncDiag] Registered enemy={enemy.GetType().Name}, scene={(hasIdentity ? scene : "<unresolved>")}, spawn={(hasIdentity ? spawn : "<unresolved>")}, generation={(hasIdentity ? generation : -1)}, enemyInstance={enemy.GetInstanceID()}, object={enemy.gameObject.name}, position={enemy.transform.position}, handler={handler.GetType().Name}, addedHandler={addedHandler}, addedSync={addedSync}");
        }
    }

    internal static void Attach(Entity entity)
    {
        if (entity is Enemy enemy && Supports(enemy)) Attach(enemy);
    }
}
