using System;
using System.Reflection;
using Blasphemous.Multiplayer.Client.Network;
using Blasphemous.Multiplayer.Client.Players;
using Framework.FrameworkCore;
using Gameplay.GameControllers.Combat;
using Gameplay.GameControllers.Entities;
using HarmonyLib;
using Tools.Level;
using Tools.Level.Interactables;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.ProgressSync;

/// <summary>
/// What a player who only watches sees of another player's execution: the enemy's own execution prefab,
/// stripped of everything that reaches for the local Penitent (interaction, prompt icon, colliders, camera,
/// slow motion, rumble). First the stun loop, then the finisher clip.
///
/// Generalised from the WheelCarrier's clone, which keeps its own copy until it moves onto this one; why each
/// part is switched off is in docs/devdocs/investigations/WHEELCARRIER_EXECUTION_CHAIN.md. The event and stun
/// timer patches that ignore a disabled <see cref="Execution"/> live in WheelCarrierEnemySyncHandler.cs and
/// cover every clone.
/// </summary>
internal sealed class ExecutionPresentation
{
    private const float FinisherMinPlayTime = 0.25f;
    // Leak guard for a clip that never reports its end.
    private const float FinisherMaxPlayTime = 20f;

    private static readonly MethodInfo FlipAnimation =
        AccessTools.Method(typeof(Execution), "FlipAnimation", new[] { typeof(EntityOrientation) });
    private static readonly FieldInfo InteractorAnimator = AccessTools.Field(typeof(Interactable), "interactorAnimator");
    private static readonly FieldInfo InteractableAnimator = AccessTools.Field(typeof(Interactable), "interactableAnimator");

    private GameObject _clone;
    private Execution _execution;
    private Animator _finisher;
    private bool _clipEntered;
    private float _finisherStartedAt;
    private string _hiddenAvatar;

    /// <summary>The stun loop at the enemy's position. Null when the prefab is missing or broken.</summary>
    internal static ExecutionPresentation Create(Enemy enemy, EntityOrientation playerSide)
    {
        EntityExecution source = enemy == null ? null : enemy.GetComponentInChildren<EntityExecution>(true);
        if (source == null || source.ExecutionPrefab == null) return null;

        var presentation = new ExecutionPresentation();
        try
        {
            presentation.Build(source.ExecutionPrefab, enemy, playerSide);
            return presentation;
        }
        catch (Exception ex)
        {
            SharedDiagnosticLogger.Warn($"[ExecutionSync] {enemy.GetType().Name} execution presentation failed: {ex.GetType().Name}: {ex.Message}");
            presentation.Destroy();
            return null;
        }
    }

    private void Build(GameObject prefab, Enemy enemy, EntityOrientation playerSide)
    {
        _clone = (GameObject)UnityEngine.Object.Instantiate(prefab, enemy.transform.position, Quaternion.identity);
        _execution = _clone.GetComponentInChildren<Execution>(true);
        if (_execution == null) throw new InvalidOperationException("the prefab has no Execution");

        // Disabled before its Start: no interaction, no kill. StuntBehaviour still reads ExecutedEntity.
        _execution.ExecutedEntity = enemy;
        _execution.ObjectOrientation = playerSide;
        _execution.enabled = false;
        foreach (Tools.UI.InputNotifier notifier in _clone.GetComponentsInChildren<Tools.UI.InputNotifier>(true)) notifier.enabled = false;
        foreach (ExecutionAnimationEvents effect in _clone.GetComponentsInChildren<ExecutionAnimationEvents>(true)) effect.enabled = false;
        foreach (Collider2D collider in _clone.GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;
    }

    /// <summary>Execution.OnUse without the interaction: side, prompt art off, USED on the one interactor animator.</summary>
    internal bool StartFinisher(string executor, EntityOrientation playerSide)
    {
        try
        {
            _finisher = InteractorAnimator?.GetValue(_execution) as Animator;
            if (_finisher == null) throw new InvalidOperationException("the prefab has no interactor animator");
            FlipAnimation?.Invoke(_execution, new object[] { playerSide });
            Animator prompt = InteractableAnimator?.GetValue(_execution) as Animator;
            if (prompt != null) prompt.gameObject.SetActive(false);
            _finisher.SetTrigger("USED");
        }
        catch (Exception ex)
        {
            SharedDiagnosticLogger.Warn($"[ExecutionSync] finisher presentation failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        _finisherStartedAt = Time.unscaledTime;
        HideAvatar(executor);
        return true;
    }

    /// <summary>True once the finisher clip has ended.</summary>
    internal bool FinisherEnded()
    {
        if (_clone == null || _finisher == null) return true;
        float age = Time.unscaledTime - _finisherStartedAt;
        if (age < FinisherMinPlayTime) return false;
        if (age >= FinisherMaxPlayTime) return true;

        // The clip ends by leaving its state, but only count that once the state was entered.
        bool playing = WheelCarrierVisualProbe.DescribeClip(_finisher) != "null";
        if (!_clipEntered)
        {
            _clipEntered = playing;
            return false;
        }
        return !playing || _finisher.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f;
    }

    internal void Destroy()
    {
        if (_clone != null) UnityEngine.Object.Destroy(_clone);
        _clone = null;
        ShowAvatar();
    }

    // The prefab draws the executor, so the real avatar is hidden meanwhile, as vanilla does to the Penitent.
    private void HideAvatar(string playerName)
    {
        OtherPlayerScript avatar = FindAvatar(playerName);
        if (avatar == null) return;
        avatar.SetPresentationVisible(false);
        _hiddenAvatar = playerName;
    }

    private void ShowAvatar()
    {
        if (_hiddenAvatar == null) return;
        OtherPlayerScript avatar = FindAvatar(_hiddenAvatar);
        _hiddenAvatar = null;
        if (avatar != null) avatar.SetPresentationVisible(true);
    }

    internal static OtherPlayerScript FindAvatar(string playerName) =>
        string.IsNullOrEmpty(playerName) || Main.Multiplayer == null || Main.Multiplayer.OtherPlayerManager == null
            ? null
            : Main.Multiplayer.OtherPlayerManager.FindActivePlayer(playerName);
}
