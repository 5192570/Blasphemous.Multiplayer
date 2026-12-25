using Gameplay.GameControllers.Entities;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>Enemy-specific gameplay bridge used by the shared enemy synchronization component.</summary>
public abstract class EnemySyncHandler : MonoBehaviour
{
    internal Enemy Enemy { get; private set; }

    // Individual handlers can tune how long their enemy commits to a selected player.
    internal virtual float TargetCommitmentDuration => 1.25f;
    /// <summary>
    /// Ground melee enemies: with several players, prefer one the enemy can walk to
    /// (<see cref="EnemyReach"/>) over one it only sees across a ledge. Off for ranged, static and
    /// flying enemies, which do not need to reach their target.
    /// </summary>
    internal virtual bool PrefersReachableTargets => false;

    /// <summary>On demand (dbg enemies): this enemy's AI state, for handlers that have one worth dumping.</summary>
    internal virtual string DescribeAiForDebug() => string.Empty;

    internal void Attach(Enemy enemy)
    {
        // EnemySyncManager.Attach runs again on late reports; handlers keep their state across it.
        if (enemy == null || ReferenceEquals(Enemy, enemy)) return;
        Enemy = enemy;
        OnAttach();
    }

    protected virtual void OnAttach() { }

    // Runs every frame from the shared sync component, before any authority decision.
    // Handlers use it to validate presentation state against the session, never to
    // invent gameplay state.
    internal virtual void OnSyncUpdate() { }

    // Called when the scene authority changes (handoff, epoch bump, reconnection).
    // Presentation that was copied from the previous authority must not survive it.
    internal virtual void OnAuthorityContextChanged(string reason) { }

    internal abstract bool IsWalking { get; }
    // True while this follower copy moves itself (a replayed jump): snapshot positions wait.
    internal virtual bool HoldsFollowerPosition => false;
    internal virtual byte SpecialState => 0;

    // Two-way parry and execution (docs/devdocs/architecture/PARRY_AND_EXECUTION.md). The player who parried
    // or executed the enemy owns the episode and reports it (EnemyStateReport); the scene host
    // mirrors it as presentation only. States: 0 normal, 1 parried, 2 executable. Handlers that
    // leave SupportsCombatStateSync off reject reports, so their parries stay local.
    internal const byte CombatStateNormal = 0;
    internal const byte CombatStateParried = 1;
    internal const byte CombatStateExecutable = 2;
    // Handlers on the shared parry core return it here; the three members below then route to it.
    // The WheelCarrier and the vicious dasher still override them with their own code.
    internal virtual EnemyParrySync ParrySync => null;
    internal virtual bool SupportsCombatStateSync => ParrySync != null;
    internal virtual byte CombatState => ParrySync != null ? ParrySync.CombatState : CombatStateNormal;
    // Host side of a guest's report: mirror the owner's state. Never call the enemy's native
    // Parry, Execution or Alive here (hard rules in docs/devdocs/RULES.md).
    internal virtual void ApplyRemoteCombatState(byte state, byte orientation, string ownerName) =>
        ParrySync?.ApplyRemote(state, ownerName);

    // A host mirror's owner can leave without any report: mirrors poll this (throttled) and end.
    // True while the named player is connected and in the scene this client is in.
    internal static bool IsPlayerInCurrentScene(string playerName)
    {
        string scene = Framework.Managers.Core.LevelManager.currentLevel?.LevelName;
        if (string.IsNullOrEmpty(playerName) || string.IsNullOrEmpty(scene) || Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null) return false;
        foreach (Players.PlayerStatus player in Main.Multiplayer.OtherPlayerManager.AllConnectedPlayers)
            if (player != null && string.Equals(player.Name, playerName, System.StringComparison.Ordinal))
                return string.Equals(player.CurrentScene, scene, System.StringComparison.Ordinal);
        return false;
    }

    internal static bool IsPlayerConnected(string playerName)
    {
        if (string.IsNullOrEmpty(playerName) || Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null) return false;
        foreach (Players.PlayerStatus player in Main.Multiplayer.OtherPlayerManager.AllConnectedPlayers)
            if (player != null && string.Equals(player.Name, playerName, System.StringComparison.Ordinal)) return true;
        return false;
    }

    // True when a death raised outside a captured hit belongs to this handler's
    // gameplay flow (the WheelCarrier riposte finisher). Everything else keeps the
    // existing hit-report path untouched.
    internal virtual bool OwnsUnattributedDeath => false;

    // True when anything that damages this copy counts as the local player's hit: a shot the player
    // knocked back or a prayer's projectile does not name the Penitent as its attacker. Other players'
    // shots never damage this copy, so nothing is counted twice.
    internal virtual bool OwnsEveryHit => false;

    internal virtual void ApplySpecialState(byte state, string authorityName) { }

    // Objects this enemy drops (EnemyPropEvent): op 0 = the authority spawned prop #index at a
    // position, op 1 = some player broke prop #index. Handlers without props ignore them.
    internal const byte PropSpawned = 0;
    internal const byte PropBroken = 1;
    // Not a prop: a follower's player guarded this enemy's attack. Only the authority acts on it.
    internal const byte PropGuarded = 2;
    internal virtual void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName) { }

    // Native attack replay on a follower, driven by the authority's EnemyAttack packet.
    // Returns false when this enemy has no attack replay or cannot attack right now.
    internal virtual bool ApplyRemoteAttack(byte orientation) => false;

    // True while ApplyRemoteAttack is replaying, so native attack hooks don't re-send it.
    internal virtual bool IsReplayingRemoteAttack => false;

    // Online, the vanilla execution (stun, finisher interaction, revive at half life) is not
    // synced; handlers that opt in make a killing hit simply kill (EnemyNoExecutionOnlinePatch).
    internal virtual bool DisableExecutionOnline => false;

    // Followers must not run the vanilla behaviour tree. Opt in when vanilla code restarts it
    // from paths a follower still runs (EnemyFollowerBehaviourStartGuard).
    internal virtual bool BlockFollowerBehaviourStart => false;
    internal abstract bool SyncHitOnDamage { get; }
    internal abstract void SetAuthority(bool authority);
    internal abstract void SetTarget(GameObject target);
    internal abstract void ApplySnapshot(byte orientation, byte state, bool walking);
    internal abstract void ApplyRemoteHit(byte orientation);
    internal abstract void ApplyAuthoritativeDamageReaction(bool dead, byte orientation);
    internal abstract void ApplyDeath();
}
