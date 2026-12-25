using System;
using Blasphemous.Multiplayer.Client.Coop;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Framework.Managers;
using Gameplay.GameControllers.AnimationBehaviours.Enemies.Bosses.Pietat.Attack;
using Gameplay.GameControllers.Bosses.PietyMonster;
using Gameplay.GameControllers.Bosses.PietyMonster.Animation;
using Gameplay.GameControllers.Bosses.PietyMonster.Attack;
using Gameplay.GameControllers.Bosses.PietyMonster.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using NodeCanvas.BehaviourTrees;
using NodeCanvas.Tasks.Conditions;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for the second boss, Ten Piedad (<see cref="PietyMonster"/>).
///
/// Vanilla is a tree that walks at the player in front, turns when nobody is in front, stomps or
/// claws whoever is at its feet and spits thorns at a distant player; losing life triggers a ground
/// smash. Stomps, claws and smashes raise roots.
///
/// The scene authority runs all of that against its committed player. A follower's tree stays
/// stopped. It walks and turns from snapshots, and replays each attack when the authority's animator
/// enters it (prop events, op 0), so the clip's own events hit its local player. Every root and thorn
/// is placed by the authority and copied one by one; each copy only hurts its own client's Penitent.
/// Thorns and the bushes they leave are shared objects: see <see cref="PietyThornSync"/>.
///
/// Protocol: no new message. EnemyPropEvent index = sequence * 32 + (facing left ? 16 : 0) + kind.
/// </summary>
public sealed class PietyMonsterEnemySyncHandler : EnemySyncHandler
{
    private const int Stomp = 1;
    private const int Claw = 2;
    private const int Smash = 3;
    private const int Rise = 4;       // stands up from the smash, facing its target
    private const int SpitStart = 5;
    private const int SpitStop = 6;
    private const int Root = 7;       // position = the root
    private const int Thorn = 8;      // position = where the thorn is aimed
    private const int KindMask = 15;
    private const int FacingLeftBit = 16;
    private const int SequenceStep = 32;

    private static readonly int WalkParameter = Animator.StringToHash("WALK");
    private static readonly int TurnParameter = Animator.StringToHash("TURN_AROUND");
    private static readonly int SpitingParameter = Animator.StringToHash("SPITING");
    private static readonly int StompState = Animator.StringToHash("Stomp");
    private static readonly int ClawState = Animator.StringToHash("Slash");
    private static readonly int SmashState = Animator.StringToHash("GroundSmash");
    private static readonly int RiseLeftState = Animator.StringToHash("SmashToIdleReverse");
    private static readonly int StartSpitState = Animator.StringToHash("StartSpit");

    // The boss of the loaded room: a cheap way out for the patch every enemy's tree runs through.
    internal static PietyMonsterEnemySyncHandler Current { get; private set; }

    private PietyMonster _boss;
    private PietyMonsterBehaviour _behaviour;
    private BehaviourTreeOwner _tree;
    private Collider2D _feet;
    private Transform _facingAnchor;
    private bool _isAuthority = true;
    private bool _wasOnline;
    // The scene started the tree on this copy, whether or not it may run here.
    private bool _treeStarted;
    private int _sequence;

    internal PietyThornSync Thorns { get; private set; }

    protected override void OnAttach()
    {
        _boss = Enemy as PietyMonster;
        if (_boss == null) return;
        _behaviour = _boss.PietyBehaviour != null ? _boss.PietyBehaviour : _boss.GetComponent<PietyMonsterBehaviour>();
        _tree = _boss.GetComponent<BehaviourTreeOwner>();
        PietyFeetAttackArea feet = _boss.GetComponentInChildren<PietyFeetAttackArea>();
        if (feet != null) _feet = feet.GetComponent<Collider2D>();
        Thorns = new PietyThornSync(_boss);
        Current = this;
    }

    private bool IsDead => _boss == null || _behaviour == null || _boss.Status.Dead;

    internal bool IsFollowerCopy => !_isAuthority && EnemySyncManager.IsConnected;

    internal override bool SyncHitOnDamage => true;
    // It turns slowly; a short commitment would keep it turning between two players.
    internal override float TargetCommitmentDuration => 3f;
    internal override bool IsWalking =>
        _boss != null && _boss.Animator != null && _boss.Animator.GetBool(WalkParameter);

    internal static PietyMonsterEnemySyncHandler Of(Component component)
    {
        if (component == null || !EnemySyncManager.IsConnected) return null;
        PietyMonster boss = component.GetComponentInParent<PietyMonster>();
        return boss == null ? null : boss.GetComponent<PietyMonsterEnemySyncHandler>();
    }

    /// <summary>For components of the room (root and bush managers), which only reference the boss.</summary>
    internal static PietyMonsterEnemySyncHandler Of(PietyMonster boss) =>
        boss == null || !EnemySyncManager.IsConnected ? null : boss.GetComponent<PietyMonsterEnemySyncHandler>();

    // ---- Roles ----

    internal override void SetAuthority(bool authority)
    {
        bool changed = authority != _isAuthority;
        _isAuthority = authority;
        if (IsDead) return;
        if (!authority)
        {
            HoldTree();
            if (changed) EndSpit();
            return;
        }
        if (!changed) return;

        // Taking over: forget whatever this copy was replaying and let the vanilla tree continue.
        EndSpit();
        _behaviour.Attacking = false;
        _behaviour.ReadyToAttack = false;
        if (_treeStarted) _behaviour.StartBehaviour();
    }

    internal override void OnAuthorityContextChanged(string reason)
    {
        // The end of a spit announced by the previous authority may never arrive.
        if (IsFollowerCopy && !IsDead) EndSpit();
    }

    private void EndSpit()
    {
        _behaviour.Spiting = false;
        if (_behaviour.SpitAttack != null) _behaviour.SpitAttack.Spitsthrown = 0;
        if (_boss.Animator != null) _boss.Animator.SetBool(SpitingParameter, false);
    }

    // The room script starts the tree when the fight begins. A follower remembers that and stops it.
    private void HoldTree()
    {
        if (_tree == null || !_tree.isRunning) return;
        _treeStarted = true;
        _behaviour.StopBehaviour();
        _behaviour.StopMovement();
    }

    internal override void OnSyncUpdate()
    {
        if (IsDead) return;
        if (!EnemySyncManager.IsConnected)
        {
            if (!_wasOnline) return;
            _wasOnline = false;
            // Back to vanilla: nothing may keep pointing at a player who is gone.
            if (Core.Logic.Penitent != null) SetTarget(Core.Logic.Penitent.gameObject);
            _behaviour.TargetOnRange = AnyPlayerAtFeet();
            return;
        }
        _wasOnline = true;
        if (_isAuthority) _behaviour.TargetOnRange = AnyPlayerAtFeet();
        else HoldTree();
    }

    // ---- Authority: senses ----

    internal override void SetTarget(GameObject target)
    {
        if (_boss == null || target == null) return;
        _boss.Target = target;
        // Vanilla gives the roots and the thorns their own copy of the target.
        if (_boss.PietyRootsManager != null) _boss.PietyRootsManager.Target = target;
        if (_behaviour != null && _behaviour.SpitAttack != null) _behaviour.SpitAttack.Target = target;
    }

    private bool AnyPlayerAtFeet()
    {
        if (_feet == null) return false;
        // IsPuppetInSensor tests by position and refuses downed players; it fits the local one too.
        if (Core.Logic.Penitent != null && EnemyRemotePerception.IsPuppetInSensor(Core.Logic.Penitent.gameObject, _feet)) return true;
        if (!EnemySyncManager.IsConnected) return false;
        foreach (OtherPlayerScript player in Main.Multiplayer.OtherPlayerManager.AllActivePlayers)
            if (player != null && player.gameObject.activeInHierarchy && EnemyRemotePerception.IsPuppetInSensor(player.gameObject, _feet)) return true;
        return false;
    }

    /// <summary>
    /// The tree asks whether a player is in front (else it turns). Answer for the committed player,
    /// so a second player in front cannot keep its back turned to the one it is after.
    /// </summary>
    internal bool TrySenseCommitted(Collider2D sensor, bool vanillaResult, out GameObject target, out bool sensed)
    {
        target = null;
        sensed = vanillaResult;
        if (!_isAuthority || IsDead || sensor == null || sensor != _behaviour.GetVisualSensor()) return false;
        target = _boss.Target;
        if (target == null || !CoopDeathManager.IsTargetable(target)) return false;
        bool local = Core.Logic.Penitent != null && target == Core.Logic.Penitent.gameObject;
        sensed = local ? vanillaResult : EnemyRemotePerception.IsPuppetInSensor(target, sensor);
        return true;
    }

    /// <summary>
    /// The tree keeps the player it saw and reads it every tick. Once that player is gone (left, or this
    /// client disconnected) the read throws and stops the tree, so the local Penitent takes the place.
    /// </summary>
    internal void ReplaceGoneTarget(CheckTrigger2D check, Collider2D sensor)
    {
        if (sensor == null || sensor != _behaviour.GetVisualSensor() || Core.Logic.Penitent == null) return;
        CheckTrigger2DRemotePlayerPatch.ReadSaved(check, out bool gone);
        if (gone) CheckTrigger2DRemotePlayerPatch.TryWriteSaved(check, Core.Logic.Penitent.gameObject);
    }

    // ---- Authority: announce ----

    private int Announce(int kind, EntityOrientation facing, Vector2 position)
    {
        if (!_isAuthority || IsDead || !EnemySyncManager.IsConnected) return 0;
        _sequence++;
        int index = _sequence * SequenceStep + (facing == EntityOrientation.Left ? FacingLeftBit : 0) + kind;
        EnemyPropSync.Send(_boss, PropSpawned, index, position);
        SharedDiagnosticLogger.Info($"[BossSync] Piety sent kind={kind} sequence={_sequence} facing={facing} position={position}");
        return index;
    }

    private void Announce(int kind) => Announce(kind, _boss.Status.Orientation, _boss.transform.position);

    internal void NoteStomp() => Announce(Stomp);
    internal void NoteClaw() => Announce(Claw);
    internal void NoteSmash() => Announce(Smash);
    internal void NoteSpitStart() => Announce(SpitStart);
    internal void NoteSpitStop() => Announce(SpitStop);
    internal void NoteRoot(Vector2 position) => Announce(Root, _boss.Status.Orientation, position);

    internal void NoteRise()
    {
        GameObject target = _boss.PietyRootsManager == null ? null : _boss.PietyRootsManager.Target;
        if (target == null) return;
        // SmashToIdleBehaviour's rule. When it turns left, the orientation only changes next frame.
        bool left = _boss.transform.position.x >= target.transform.position.x;
        Announce(Rise, left ? EntityOrientation.Left : EntityOrientation.Right, _boss.transform.position);
    }

    internal int AnnounceThorn(Vector2 aim) => Announce(Thorn, _boss.Status.Orientation, aim);

    // ---- Follower: snapshots ----

    internal override void ApplySnapshot(byte orientation, byte state, bool walking)
    {
        if (IsDead) return;
        _boss.entityCurrentState = (EntityStates)state;
        Animator animator = _boss.Animator;
        if (animator == null) return;
        if (animator.GetBool(WalkParameter) != walking) animator.SetBool(WalkParameter, walking);

        // The turn is a clip of its own: its start flips the orientation, its end flips the sprite.
        if (_behaviour.TurningAround) return;
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        if (_boss.Status.Orientation != (EntityOrientation)orientation)
        {
            // During an attack the turn waits; the snapshots keep asking.
            if (info.IsName("Idle") || info.IsName("Walk")) animator.SetBool(TurnParameter, true);
        }
        else if (animator.GetBool(TurnParameter) && !info.IsName("WalkToTurnAround"))
            animator.SetBool(TurnParameter, false);
    }

    private void Face(EntityOrientation orientation)
    {
        if (_boss.Status.Orientation != orientation) _boss.SetOrientation(orientation);
    }

    // ---- Follower: replay ----

    internal override void ApplyRemotePropEvent(byte op, int index, Vector2 position, string sourcePlayerName)
    {
        if (op == PropBroken)
        {
            // Anyone's to announce, and still valid while the boss dies.
            Thorns?.ApplyBroken(index);
            return;
        }
        if (op != PropSpawned || _isAuthority || IsDead) return;

        int kind = index & KindMask;
        EntityOrientation facing = (index & FacingLeftBit) != 0 ? EntityOrientation.Left : EntityOrientation.Right;
        // Keeps the numbers unique if this copy takes over.
        _sequence = Mathf.Max(_sequence, index / SequenceStep);
        SharedDiagnosticLogger.Info($"[BossSync] Piety replaying kind={kind} sequence={index / SequenceStep} facing={facing} position={position} from {sourcePlayerName}");
        switch (kind)
        {
            case Stomp:
                Play(StompState, facing);
                break;
            case Claw:
                Play(ClawState, facing);
                break;
            case Smash:
                Play(SmashState, facing);
                break;
            case Rise:
                ReplayRise(facing);
                break;
            case SpitStart:
                Play(StartSpitState, facing);
                if (_boss.Animator != null) _boss.Animator.SetBool(SpitingParameter, true);
                break;
            case SpitStop:
                EndSpit();
                break;
            case Root:
                if (_boss.PietyRootsManager != null) _boss.PietyRootsManager.GetRoot(position);
                break;
            case Thorn:
                Face(facing);
                Thorns?.Replay(index, position);
                break;
        }
    }

    private void Play(int state, EntityOrientation facing)
    {
        Animator animator = _boss.Animator;
        if (animator == null) return;
        Face(facing);
        animator.SetBool(WalkParameter, false);
        animator.SetBool(TurnParameter, false);
        animator.SetBool(SpitingParameter, false);
        // The stomp clip shrinks the hurtbox and restores it at its end, which this may cut short.
        PietyStompAttack stomp = _behaviour.StompAttack;
        if (_boss.AnimatorBridge != null && stomp != null && stomp.DefaultDamageAreaSize != Vector2.zero)
            _boss.AnimatorBridge.SetDefaultDamageArea();
        animator.Play(state, 0, 0f);
    }

    private void ReplayRise(EntityOrientation facing)
    {
        if (_boss.BodyBarrier != null) _boss.BodyBarrier.EnableCollider();
        if (_boss.Status.Orientation == facing || _boss.Animator == null) return;
        // As vanilla: turning left has its own clip, turning right only flips the sprite.
        if (facing == EntityOrientation.Left) _boss.Animator.Play(RiseLeftState, 0, 0f);
        else Face(facing);
    }

    /// <summary>
    /// SmashToIdleBehaviour turns the boss to the roots' target, which a follower does not know. It
    /// is given a point straight ahead, so it changes nothing, and the Rise event does the turn.
    /// </summary>
    internal GameObject PointAhead()
    {
        if (_facingAnchor == null)
        {
            _facingAnchor = new GameObject("CoopFacingAnchor").transform;
            _facingAnchor.SetParent(_boss.transform, false);
        }
        float side = _boss.Status.Orientation == EntityOrientation.Left ? -1f : 1f;
        _facingAnchor.position = _boss.transform.position + Vector3.right * side;
        return _facingAnchor.gameObject;
    }

    // ---- Hits and death ----

    internal override void ApplyRemoteHit(byte orientation)
    {
        if (IsDead || _boss.DamageEffect == null) return;
        _boss.DamageEffect.Blink(0f, 0.1f);
    }

    internal override void ApplyAuthoritativeDamageReaction(bool dead, byte orientation)
    {
        if (dead) ApplyDeath();
        else ApplyRemoteHit(orientation);
    }

    internal override void ApplyDeath()
    {
        // A local killing hit already ran the whole vanilla death.
        if (IsDead) return;
        // OnDeath stops the tree, plays the clip and makes the BossFightManager end the fight.
        _boss.KillInstanteneously();
        if (_boss.DamageArea != null && _boss.DamageArea.DamageAreaCollider != null)
            _boss.DamageArea.DamageAreaCollider.enabled = false;
        Core.Logic.CameraManager.ScreenEffectsManager.ScreenModeBW(0.5f);
    }

    internal override string DescribeAiForDebug() =>
        _behaviour == null ? string.Empty :
            $"tree={(_tree != null && _tree.isRunning)}, started={_treeStarted}, atFeet={_behaviour.TargetOnRange}, ready={_behaviour.ReadyToAttack}, " +
            $"attacking={_behaviour.Attacking}, spiting={_behaviour.Spiting}, stomps={_behaviour.StompAttackCounter}, phase={_boss.CurrentBossStatus}";
}

// ---- Attacks: announced when the authority's animator enters them ----

[HarmonyPatch(typeof(PietatStompAttackBehaviour), nameof(PietatStompAttackBehaviour.OnStateEnter))]
internal static class PietyStompSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(Animator animator) => PietyMonsterEnemySyncHandler.Of(animator)?.NoteStomp();
}

[HarmonyPatch(typeof(PietatSlashAttackBehaviour), nameof(PietatSlashAttackBehaviour.OnStateEnter))]
internal static class PietyClawSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(Animator animator) => PietyMonsterEnemySyncHandler.Of(animator)?.NoteClaw();
}

[HarmonyPatch(typeof(SmashAttackBehaviour), nameof(SmashAttackBehaviour.OnStateEnter))]
internal static class PietySmashSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(Animator animator) => PietyMonsterEnemySyncHandler.Of(animator)?.NoteSmash();
}

[HarmonyPatch(typeof(SmashToIdleBehaviour), nameof(SmashToIdleBehaviour.OnStateEnter))]
internal static class PietyRiseSyncPatch
{
    [HarmonyPrefix]
    private static void Prefix(Animator animator, out GameObject __state)
    {
        __state = null;
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Of(animator);
        if (handler == null || !handler.IsFollowerCopy) return;
        PietyRootsManager roots = ((PietyMonster)handler.Enemy).PietyRootsManager;
        __state = roots.Target;
        roots.Target = handler.PointAhead();
    }

    [HarmonyPostfix]
    private static void Postfix(Animator animator, GameObject __state)
    {
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Of(animator);
        if (handler == null) return;
        if (handler.IsFollowerCopy) ((PietyMonster)handler.Enemy).PietyRootsManager.Target = __state;
        else handler.NoteRise();
    }
}

/// <summary>Entering the spit picks its aim points; a follower's thorns are aimed by the authority.</summary>
[HarmonyPatch(typeof(PietyStartSpitBehaviour), nameof(PietyStartSpitBehaviour.OnStateEnter))]
internal static class PietySpitStartSyncPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Animator animator)
    {
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Of(animator);
        return handler == null || !handler.IsFollowerCopy;
    }

    [HarmonyPostfix]
    private static void Postfix(Animator animator) => PietyMonsterEnemySyncHandler.Of(animator)?.NoteSpitStart();
}

/// <summary>Only the end of a volley calls this in vanilla.</summary>
[HarmonyPatch(typeof(PietyMonsterAnimatorInyector), nameof(PietyMonsterAnimatorInyector.StopSpiting))]
internal static class PietySpitStopSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(PietyMonsterAnimatorInyector __instance) =>
        PietyMonsterEnemySyncHandler.Of(__instance)?.NoteSpitStop();
}

/// <summary>A follower's clips must not throw thorns or raise roots of their own.</summary>
[HarmonyPatch]
internal static class PietyFollowerClipEventsPatch
{
    private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(PietyAnimatorBridge), nameof(PietyAnimatorBridge.Spit));
        yield return AccessTools.Method(typeof(PietyAnimatorBridge), nameof(PietyAnimatorBridge.LaunchRoots));
        yield return AccessTools.Method(typeof(PietyAnimatorBridge), nameof(PietyAnimatorBridge.LaunchDominoRoots));
    }

    [HarmonyPrefix]
    private static bool Prefix(PietyAnimatorBridge __instance)
    {
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Of(__instance);
        return handler == null || !handler.IsFollowerCopy;
    }
}

[HarmonyPatch(typeof(PietyRootsManager), nameof(PietyRootsManager.GetRoot))]
internal static class PietyRootSyncPatch
{
    [HarmonyPostfix]
    private static void Postfix(PietyRootsManager __instance, Vector2 rootPosition) =>
        PietyMonsterEnemySyncHandler.Of(__instance.PietyMonster)?.NoteRoot(rootPosition);
}

/// <summary>
/// Crossing a life threshold starts a ground smash. A follower only keeps the phase (it drives the
/// music, and a copy that takes over must not smash for thresholds already passed).
/// </summary>
[HarmonyPatch(typeof(PietyMonsterBehaviour), "SetNewBossStatus")]
internal static class PietyPhasePatch
{
    [HarmonyPrefix]
    private static bool Prefix(PietyMonsterBehaviour __instance, PietyMonster.BossStatus currentStatus)
    {
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Of(__instance);
        if (handler == null || !handler.IsFollowerCopy) return true;
        ((PietyMonster)handler.Enemy).CurrentBossStatus = currentStatus;
        return false;
    }
}

/// <summary>The tree's "player in front" check, answered for the committed player on the authority.</summary>
[HarmonyPatch(typeof(CheckTrigger2D), "OnCheck")]
internal static class PietyFrontSensorPatch
{
    private static bool _failed;

    [HarmonyPostfix]
    private static void Postfix(CheckTrigger2D __instance, ref bool __result)
    {
        PietyMonsterEnemySyncHandler handler = PietyMonsterEnemySyncHandler.Current;
        if (_failed || handler == null || __instance == null) return;
        // An exception here would stop the tree every frame: give up once instead.
        try
        {
            Collider2D sensor = __instance.agent;
            handler.ReplaceGoneTarget(__instance, sensor);
            if (!EnemySyncManager.IsConnected) return;
            if (!handler.TrySenseCommitted(sensor, __result, out GameObject target, out bool sensed)) return;
            __instance.saveGameObjectAs.value = target;
            __result = sensed;
        }
        catch (Exception e)
        {
            _failed = true;
            SharedDiagnosticLogger.Warn($"[BossSync] Piety front sensor patch disabled after error: {e.GetType().Name}: {e.Message}");
        }
    }
}
