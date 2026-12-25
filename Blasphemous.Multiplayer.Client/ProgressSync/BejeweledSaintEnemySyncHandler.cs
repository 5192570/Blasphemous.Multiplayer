using System;
using Blasphemous.Multiplayer.Client.Network;
using Framework.Managers;
using Gameplay.GameControllers.Bosses.BejeweledSaint;
using Gameplay.GameControllers.Bosses.BejeweledSaint.IA;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Gameplay adapter for Melquiades, the Exhumed Archbishop (<see cref="BejeweledSaintHead"/>), on the
/// shared attack replay (<see cref="BossReplayHandler"/>).
///
/// The head is the enemy and hangs from the whole body, so its own position is never sent; the body's
/// is, with every attack. The body falls once enough of the arms that carry it are broken. Arms are
/// props with their own small life, so every hit on one is repeated on every copy, and the host says
/// when the body falls, for a copy whose count came out different.
/// Vanilla has no death method here: everything hangs on OnDeath.
/// </summary>
public sealed class BejeweledSaintEnemySyncHandler : BossReplayHandler
{
    private const int ReactionFall = 100;
    // Reactions 1..n: the arm with this number was hit.
    private const float BodySnapDistance = 0.3f;

    private BejeweledSaintHead _boss;
    private BejeweledSaintBehaviour _behaviour;
    private BejeweledSaintBoss _body;
    private Core.SimpleEvent _onFall;
    private static bool _applyingArmHit;

    protected override void OnAttach()
    {
        base.OnAttach();
        _boss = Enemy as BejeweledSaintHead;
        if (_boss == null) return;
        _behaviour = _boss.GetComponent<BejeweledSaintBehaviour>();
        _body = _boss.WholeBoss != null ? _boss.WholeBoss : _boss.GetComponentInParent<BejeweledSaintBoss>();
        if (_body == null || _body.HoldersManager == null) return;
        _onFall = NoteFall;
        _body.HoldersManager.OnBossCollapse = (Core.SimpleEvent)Delegate.Combine(_body.HoldersManager.OnBossCollapse, _onFall);
    }

    // The fallen body launches nothing; attacks that arrive meanwhile wait until it is up again.
    protected override bool IsBusy => _behaviour.currentState == BejeweledSaintBehaviour.BOSS_STATES.MID_ACTION || _behaviour.IsBossCollapsed;
    protected override bool IsFree => _behaviour.currentState == BejeweledSaintBehaviour.BOSS_STATES.AVAILABLE_FOR_ACTION;
    protected override float ForceAfter => _behaviour.IsBossCollapsed ? 20f : 5f;
    internal override bool HoldsFollowerPosition => true;

    protected override Vector2 AttackData => _body.transform.position;

    // The height belongs to the sway of the body, only the place in the room is the host's.
    protected override void PrepareReplay(int kind, Vector2 data)
    {
        Vector3 position = _body.transform.position;
        if (Mathf.Abs(position.x - data.x) > BodySnapDistance)
            _body.transform.position = new Vector3(data.x, position.y, position.z);
    }

    protected override void Launch(int kind) => _behaviour.LaunchAction((BejeweledSaintBehaviour.BEJEWELLED_ATTACKS)kind);

    protected override void Flash()
    {
        _body.Audio.PlayHeadDamage();
        if (_boss.DamageEffect != null) _boss.DamageEffect.Blink(0f, 0.1f);
        _boss.AnimatorInyector.HeadDamage();
    }

    protected override void ReactToHit() => _behaviour.Damage();

    protected override void PlayDeath() { }

    // ---- Arms ----

    internal static void NoteArmHit(BejeweledSaintHolder arm)
    {
        if (_applyingArmHit || arm == null || !EnemySyncManager.IsConnected) return;
        // A broken arm hangs from the room, so look for the fight instead of a parent.
        if (Running(0) is not BejeweledSaintEnemySyncHandler handler) return;
        int index = Array.IndexOf(handler._body.HoldersManager.Holders, arm);
        if (index >= 0) handler.SendReaction(index + 1, arm.transform.position);
    }

    private void NoteFall()
    {
        if (IsAuthorityCopy) SendReaction(ReactionFall, _body.transform.position);
    }

    protected override void ApplyReaction(int reaction, Vector2 data, string playerName)
    {
        BsHolderManager arms = _body.HoldersManager;
        if (_behaviour.IsBossCollapsed) return;
        if (reaction == ReactionFall)
        {
            if (IsAuthorityCopy) return;
            SharedDiagnosticLogger.Info("[BossSync] BejeweledSaint fell on the host first");
            arms.CollapsedHoldersAmount = 0;
            arms.EnableHoldersDamageArea(false);
            arms.OnBossCollapse?.Invoke();
            return;
        }
        if (reaction > arms.Holders.Length) return;
        _applyingArmHit = true;
        try { arms.Holders[reaction - 1].Damage(default); }
        finally { _applyingArmHit = false; }
    }
}

[HarmonyPatch(typeof(BejeweledSaintBehaviour), nameof(BejeweledSaintBehaviour.LaunchAction))]
internal static class BejeweledSaintLaunchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(BejeweledSaintBehaviour __instance, BejeweledSaintBehaviour.BEJEWELLED_ATTACKS atk)
    {
        BejeweledSaintEnemySyncHandler handler = __instance.GetComponent<BejeweledSaintEnemySyncHandler>();
        return handler == null || handler.AllowLaunch((int)atk);
    }
}

[HarmonyPatch(typeof(BejeweledSaintHolder), nameof(BejeweledSaintHolder.Damage), new[] { typeof(Hit) })]
internal static class BejeweledSaintArmHitPatch
{
    [HarmonyPostfix]
    private static void Postfix(BejeweledSaintHolder __instance) => BejeweledSaintEnemySyncHandler.NoteArmHit(__instance);
}

/// <summary>
/// The beams of light fall in a shuffled order from a System.Random of their own, which
/// <see cref="BossCodePatch"/> does not see. Give it the seed of the running attack.
/// </summary>
[HarmonyPatch(typeof(BsDivineBeamManager), nameof(BsDivineBeamManager.InstantiateDivineBeams))]
internal static class BejeweledSaintBeamOrderPatch
{
    private const int Site = 0x42534200;

    private static class Fields
    {
        internal static readonly System.Reflection.FieldInfo Random = AccessTools.Field(typeof(BsDivineBeamManager), "rnd");
    }

    [HarmonyPrefix]
    private static void Prefix(BsDivineBeamManager __instance)
    {
        if (BossRandom.TryNext(Site, out float value))
            Fields.Random.SetValue(__instance, new System.Random((int)(value * int.MaxValue)));
    }
}
