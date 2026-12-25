using System.Collections.Generic;
using System.Reflection;
using Gameplay.GameControllers.Bosses.Snake;
using HarmonyLib;
using Maikel.StatelessFSM;
using Plugins.Maikel.StateMachine;
using UnityEngine;
using Attack = Gameplay.GameControllers.Bosses.Snake.SnakeBehaviour.SNAKE_ATTACKS;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Sierpes (<see cref="Snake"/>), on the shared attack replay
/// (<see cref="BossAutomaticReplayHandler"/>).
///
/// Vanilla asks the camera which of the two heads is in view and attacks with that one. Two players
/// can look at different places, so in co-op the heads' own places answer that question. The snake
/// itself never moves; each attack carries the part of the fight instead of a position.
/// </summary>
public sealed class SnakeEnemySyncHandler : BossAutomaticReplayHandler
{
    // A head rests 2 units inside the arena and leaves to 8 units outside of it.
    private const float VisibleMargin = 3f;

    // Private vanilla members, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<SnakeBehaviour, StateMachine<SnakeBehaviour>> States =
            AccessTools.FieldRefAccess<SnakeBehaviour, StateMachine<SnakeBehaviour>>("_fsm");
        internal static readonly AccessTools.FieldRef<SnakeBehaviour, State<SnakeBehaviour>> Idle =
            AccessTools.FieldRefAccess<SnakeBehaviour, State<SnakeBehaviour>>("stIdle");
        internal static readonly AccessTools.FieldRef<SnakeBehaviour, List<Attack>> Queue =
            AccessTools.FieldRefAccess<SnakeBehaviour, List<Attack>>("queuedAttacks");
        internal static readonly AccessTools.FieldRef<SnakeBehaviour, Attack> LastAttack =
            AccessTools.FieldRefAccess<SnakeBehaviour, Attack>("lastAttack");
        internal static readonly AccessTools.FieldRef<SnakeBehaviour, Attack> AttackBefore =
            AccessTools.FieldRefAccess<SnakeBehaviour, Attack>("prevToLastAttack");
        internal static readonly AccessTools.FieldRef<SnakeBehaviour, SnakeBehaviour.SnakeFightParameters> FightPart =
            AccessTools.FieldRefAccess<SnakeBehaviour, SnakeBehaviour.SnakeFightParameters>("currentFightParameters");
        internal static readonly MethodInfo Launch = AccessTools.Method(typeof(SnakeBehaviour), "LaunchAction");
        internal static readonly MethodInfo Wait = AccessTools.Method(typeof(SnakeBehaviour), "WaitBetweenActions");
        internal static readonly MethodInfo EnterNextPart = AccessTools.Method(typeof(SnakeBehaviour), "SwapFightParametersIfNeeded");
        internal static readonly MethodInfo QueueClimb = AccessTools.Method(typeof(SnakeBehaviour), "QeuePhaseSwitchAttacks");
        internal static readonly MethodInfo Flash = AccessTools.Method(typeof(Snake), "DamageFlash");
    }

    private Snake _boss;
    private SnakeBehaviour _behaviour;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Snake;
        if (_boss != null) _behaviour = _boss.GetComponent<SnakeBehaviour>();
    }

    protected override bool IsIdle
    {
        get
        {
            StateMachine<SnakeBehaviour> states = Fields.States(_behaviour);
            return states != null && states.IsInState(Fields.Idle(_behaviour));
        }
    }

    // Climbing waits for the local camera, which can take a while.
    protected override float ForceAfter => 15f;

    protected override Vector2 AttackData =>
        new(_behaviour.AllFightParameters.IndexOf(Fields.FightPart(_behaviour)), 0f);

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        int part = (int)data.x;
        if (part >= 0 && part < _behaviour.AllFightParameters.Count)
            Fields.FightPart(_behaviour) = _behaviour.AllFightParameters[part];
        Unqueue(Fields.Queue(_behaviour), (Attack)kind);
    }

    protected override void LaunchVanilla(int kind)
    {
        Fields.Launch.Invoke(_behaviour, new object[] { (Attack)kind });
        // What vanilla notes where it picks the attack, which a follower never does.
        Fields.AttackBefore(_behaviour) = Fields.LastAttack(_behaviour);
        Fields.LastAttack(_behaviour) = (Attack)kind;
    }

    protected override void RestartWait() => Fields.Wait.Invoke(_behaviour, null);

    protected override void Flash() => Fields.Flash.Invoke(_boss, null);

    // SnakeBehaviour.Damage without the sparks and blood of the local player's sword.
    protected override void ReactToHit()
    {
        if ((bool)Fields.EnterNextPart.Invoke(_behaviour, null)) Fields.QueueClimb.Invoke(_behaviour, null);
    }

    protected override void DisableDamageArea()
    {
        _boss.TongueLeftOpenMouth.DamageAreaCollider.enabled = false;
        _boss.TongueRightOpenMouth.DamageAreaCollider.enabled = false;
        _boss.TongueLeftIdleMouth.DamageAreaCollider.enabled = false;
        _boss.TongueRightIdleMouth.DamageAreaCollider.enabled = false;
    }

    protected override void PlayDeath() => _behaviour.Death();

    internal bool IsLeftHeadIn => _boss.HeadLeft.transform.position.x > _behaviour.BattleBounds.xMin - VisibleMargin;
    internal bool IsRightHeadIn => _boss.HeadRight.transform.position.x < _behaviour.BattleBounds.xMax + VisibleMargin;
}

[HarmonyPatch(typeof(SnakeBehaviour), "LaunchAction")]
internal static class SnakeLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(SnakeBehaviour __instance, Attack action)
    {
        // The intro belongs to the room, its death to the shared death path.
        if (action == Attack.INTRO || action == Attack.DEATH) return true;
        SnakeEnemySyncHandler handler = __instance.GetComponent<SnakeEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)action);
    }
}

[HarmonyPatch(typeof(Snake), nameof(Snake.IsLeftHeadVisible), MethodType.Getter)]
internal static class SnakeLeftHeadPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Snake __instance, ref bool __result)
    {
        SnakeEnemySyncHandler handler = EnemySyncManager.IsConnected ? __instance.GetComponent<SnakeEnemySyncHandler>() : null;
        if (handler == null) return true;
        __result = handler.IsLeftHeadIn;
        return false;
    }
}

[HarmonyPatch(typeof(Snake), nameof(Snake.IsRightHeadVisible), MethodType.Getter)]
internal static class SnakeRightHeadPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Snake __instance, ref bool __result)
    {
        SnakeEnemySyncHandler handler = EnemySyncManager.IsConnected ? __instance.GetComponent<SnakeEnemySyncHandler>() : null;
        if (handler == null) return true;
        __result = handler.IsRightHeadIn;
        return false;
    }
}
