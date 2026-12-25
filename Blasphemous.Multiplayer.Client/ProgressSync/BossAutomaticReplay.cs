using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// Shared part of the bosses that have no behaviour tree (the Amanecidas, Isidora, Sierpes): when
/// their wait between attacks ends they pick the next attack themselves, once. A follower's copy does
/// not pick, so it stays where it is until the authority's attack arrives, and a copy that becomes the
/// authority has to be woken again.
/// </summary>
public abstract class BossAutomaticReplayHandler : BossReplayHandler
{
    private bool _waitsForAuthority;
    private bool _introPlayed;

    /// <summary>Vanilla's idle state, between two attacks.</summary>
    protected abstract bool IsIdle { get; }

    /// <summary>Vanilla's own launch method.</summary>
    protected abstract void LaunchVanilla(int kind);

    /// <summary>Start vanilla's wait between attacks, which ends in the next pick.</summary>
    protected abstract void RestartWait();

    protected sealed override bool IsFree => _waitsForAuthority || IsIdle;
    protected sealed override bool IsBusy => !IsFree;
    // Some of them are already idle before the fight; the first pick is the end of the intro.
    protected sealed override bool IntroPlayed => _introPlayed;
    // Several attacks repeat themselves and take longer than the usual five seconds.
    protected override float ForceAfter => 12f;

    /// <summary>This copy reached the moment where vanilla picks an attack.</summary>
    internal void NotePick()
    {
        _introPlayed = true;
        if (IsFollowerCopy) _waitsForAuthority = true;
    }

    /// <summary>The local reaction to a hit starts something new, so this copy is not waiting any more.</summary>
    protected void StopWaiting() => _waitsForAuthority = false;

    protected sealed override void Launch(int kind)
    {
        _waitsForAuthority = false;
        try
        {
            LaunchVanilla(kind);
        }
        catch
        {
            _waitsForAuthority = true;
            throw;
        }
    }

    protected override void OnPromoted()
    {
        if (!_waitsForAuthority) return;
        _waitsForAuthority = false;
        RestartWait();
    }
}

/// <summary>Runs beside <see cref="BossFollowerChoicePatch"/>, which stops the pick on followers.</summary>
[HarmonyPatch]
internal static class BossAutomaticPickPatch
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Amanecidas.AmanecidasBehaviour), "LaunchAutomaticAction");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Isidora.IsidoraBehaviour), "LaunchAutomaticAction");
        yield return AccessTools.Method(typeof(Gameplay.GameControllers.Bosses.Snake.SnakeBehaviour), "LaunchAutomaticAction");
    }

    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    private static void Prefix(MonoBehaviour __instance)
    {
        BossAutomaticReplayHandler handler = __instance.GetComponent<BossAutomaticReplayHandler>();
        if (handler != null) handler.NotePick();
    }
}
