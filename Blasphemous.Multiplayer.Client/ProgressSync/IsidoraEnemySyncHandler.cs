using System.Collections.Generic;
using System.Reflection;
using Gameplay.GameControllers.Bosses.Isidora;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using Maikel.StatelessFSM;
using Plugins.Maikel.StateMachine;
using UnityEngine;
using Attack = Gameplay.GameControllers.Bosses.Isidora.IsidoraBehaviour.ISIDORA_ATTACKS;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Isidora, Voice of the Dead (<see cref="Isidora"/>), on the shared attack
/// replay (<see cref="BossAutomaticReplayHandler"/>).
///
/// Her attacks follow the bars of the music. Every client keeps its own music, so a follower may be
/// up to one bar behind the host, but on each screen the attacks fit what that player hears.
/// </summary>
public sealed class IsidoraEnemySyncHandler : BossAutomaticReplayHandler
{
    // Private vanilla members, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<IsidoraBehaviour, StateMachine<IsidoraBehaviour>> States =
            AccessTools.FieldRefAccess<IsidoraBehaviour, StateMachine<IsidoraBehaviour>>("_fsm");
        internal static readonly AccessTools.FieldRef<IsidoraBehaviour, State<IsidoraBehaviour>> Idle =
            AccessTools.FieldRefAccess<IsidoraBehaviour, State<IsidoraBehaviour>>("stIdle");
        internal static readonly AccessTools.FieldRef<IsidoraBehaviour, List<Attack>> Queue =
            AccessTools.FieldRefAccess<IsidoraBehaviour, List<Attack>>("queuedAttacks");
        internal static readonly AccessTools.FieldRef<IsidoraBehaviour, Attack> LastAttack =
            AccessTools.FieldRefAccess<IsidoraBehaviour, Attack>("lastAttack");
        internal static readonly AccessTools.FieldRef<IsidoraBehaviour, Attack> AttackBefore =
            AccessTools.FieldRefAccess<IsidoraBehaviour, Attack>("secondLastAttack");
        internal static readonly MethodInfo Launch = AccessTools.Method(typeof(IsidoraBehaviour), "LaunchAction");
        internal static readonly MethodInfo Wait = AccessTools.Method(typeof(IsidoraBehaviour), "WaitBetweenActions");
    }

    private Isidora _boss;
    private IsidoraBehaviour _behaviour;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as Isidora;
        if (_boss != null) _behaviour = _boss.GetComponent<IsidoraBehaviour>();
    }

    protected override bool IsIdle
    {
        get
        {
            StateMachine<IsidoraBehaviour> states = Fields.States(_behaviour);
            return states != null && states.IsInState(Fields.Idle(_behaviour));
        }
    }

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        base.PrepareReplay(kind, data);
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

    protected override void Flash() => _boss.DamageFlash();

    protected override void ReactToHit() => _behaviour.Damage(default(Hit));

    protected override void PlayDeath() => _behaviour.Death();
}

[HarmonyPatch(typeof(IsidoraBehaviour), "LaunchAction")]
internal static class IsidoraLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(IsidoraBehaviour __instance, Attack action)
    {
        IsidoraEnemySyncHandler handler = __instance.GetComponent<IsidoraEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)action);
    }
}
