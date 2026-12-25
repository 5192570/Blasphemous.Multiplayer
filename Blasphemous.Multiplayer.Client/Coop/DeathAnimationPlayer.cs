using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>Plays a death state backwards on an animator, as a stand-in for getting up.</summary>
internal class DeathAnimationPlayer
{
    internal const float RiseSeconds = 1f;
    /// <summary>Normalized time of the held last frame.</summary>
    internal const float HeldTime = 0.98f;

    private int _state;
    private float _start;

    internal bool Active => _state != 0;

    internal void Start(int state)
    {
        _state = state;
        _start = Time.time;
    }

    /// <summary>Shows the frame for now. False once standing.</summary>
    internal bool Advance(Animator animator)
    {
        float left = 1f - (Time.time - _start) / RiseSeconds;
        if (left <= 0f || animator == null) return false;
        animator.enabled = true;
        animator.speed = 0f;
        animator.Play(_state, 0, HeldTime * left);
        return true;
    }

    internal void Stop(Animator animator)
    {
        if (!Active) return;
        _state = 0;
        if (animator != null) animator.speed = 1f;
    }
}
