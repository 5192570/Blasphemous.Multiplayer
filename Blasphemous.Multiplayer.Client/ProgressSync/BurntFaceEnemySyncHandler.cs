using System.Collections.Generic;
using Gameplay.GameControllers.Bosses.BurntFace;
using Gameplay.GameControllers.Bosses.BurntFace.AI;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Our Lady of the Charred Visage (<see cref="BurntFace"/>), on the shared attack
/// replay (<see cref="BossReplayHandler"/>).
///
/// The face and its two hands move along points the attack picks, so nothing is positioned from
/// snapshots. Vanilla decides three things from the fight so far: where the face stands, how many hand
/// attacks came since it last moved (the third one makes it move instead), and whether the second hand
/// is out. They are sent with every attack, so a copy that missed something is right again at the next.
/// A fireball knocked back at the face counts for the player who knocked it back.
/// </summary>
public sealed class BurntFaceEnemySyncHandler : BossReplayHandler
{
    // Private vanilla fields, touched only from guarded code (docs/devdocs/RULES.md).
    private static class Fields
    {
        internal static readonly AccessTools.FieldRef<BurntFaceBehaviour, BOSS_POSITIONS> Position =
            AccessTools.FieldRefAccess<BurntFaceBehaviour, BOSS_POSITIONS>("_currentPosition");
        internal static readonly AccessTools.FieldRef<BurntFaceBehaviour, bool> BothHands =
            AccessTools.FieldRefAccess<BurntFaceBehaviour, bool>("useBothHands");
        internal static readonly AccessTools.FieldRef<BurntFaceBehaviour, List<BurntFaceBehaviour.BURNTFACE_ATTACKS>> Queue =
            AccessTools.FieldRefAccess<BurntFaceBehaviour, List<BurntFaceBehaviour.BURNTFACE_ATTACKS>>("queuedActions");
        internal static readonly AccessTools.FieldRef<BurntFaceBehaviour, Coroutine> Routine =
            AccessTools.FieldRefAccess<BurntFaceBehaviour, Coroutine>("currentCoroutine");
    }

    private BurntFace _boss;
    private BurntFaceBehaviour _behaviour;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as BurntFace;
        if (_boss != null) _behaviour = _boss.GetComponent<BurntFaceBehaviour>();
    }

    protected override bool IsBusy => _behaviour.currentState == BOSS_STATES.MID_ACTION;
    protected override bool IsFree => _behaviour.currentState == BOSS_STATES.AVAILABLE_FOR_ACTION;
    internal override bool HoldsFollowerPosition => true;

    // x = hand attacks since the last move (0-3) + 4 * position (0-2) + 16 when both hands are out.
    protected override Vector2 AttackData =>
        new(_behaviour.HandAttackCounter + 4 * (int)Fields.Position(_behaviour) + (Fields.BothHands(_behaviour) ? 16 : 0), 0f);

    protected override void PrepareReplay(int kind, Vector2 data)
    {
        int packed = Mathf.RoundToInt(data.x);
        _behaviour.HandAttackCounter = packed & 3;
        Fields.Position(_behaviour) = (BOSS_POSITIONS)((packed >> 2) & 3);
        Fields.BothHands(_behaviour) = (packed & 16) != 0;
        Unqueue(Fields.Queue(_behaviour), (BurntFaceBehaviour.BURNTFACE_ATTACKS)kind);
        // Vanilla never stops the wait between two attacks; it would end the new attack too early.
        Coroutine wait = Fields.Routine(_behaviour);
        if (_behaviour.currentState == BOSS_STATES.WAITING && wait != null) _behaviour.StopCoroutine(wait);
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((BurntFaceBehaviour.BURNTFACE_ATTACKS)kind);

    protected override void Flash() => _boss.DamageFlash();

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() => _behaviour.Death();
}

[HarmonyPatch(typeof(BurntFaceBehaviour), nameof(BurntFaceBehaviour.LaunchAction))]
internal static class BurntFaceLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(BurntFaceBehaviour __instance, BurntFaceBehaviour.BURNTFACE_ATTACKS atk)
    {
        BurntFaceEnemySyncHandler handler = __instance.GetComponent<BurntFaceEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}
