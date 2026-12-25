using System.Collections.Generic;
using UnityEngine;

namespace Blasphemous.Multiplayer.Client.Coop;

/// <summary>
/// Remembers the sprites a death showed and plays them backwards, as a stand-in for getting up.
/// The animator stays off meanwhile: scrubbing it backwards fires the clip's sound events every frame.
/// </summary>
internal class DeathAnimationPlayer
{
    internal const float RiseSeconds = 1f;

    private readonly List<Sprite> _frames = new List<Sprite>();
    // The last full death seen on anyone, for a body that was already down when we arrived.
    private static readonly List<Sprite> _lastSeen = new List<Sprite>();
    private float _start;

    internal bool Active { get; private set; }

    internal void Record(Sprite sprite)
    {
        if (sprite != null && (_frames.Count == 0 || _frames[_frames.Count - 1] != sprite))
            _frames.Add(sprite);
    }

    internal void Clear()
    {
        Active = false;
        _frames.Clear();
    }

    /// <summary>False if no death was seen, so there is nothing to play.</summary>
    internal bool Start()
    {
        _start = Time.time;
        if (_frames.Count > 1)
        {
            _lastSeen.Clear();
            _lastSeen.AddRange(_frames);
        }
        else
        {
            _frames.Clear();
            _frames.AddRange(_lastSeen);
        }
        Active = _frames.Count > 1;
        return Active;
    }

    /// <summary>Shows the frame for now. False once standing.</summary>
    internal bool Advance(SpriteRenderer renderer, Animator animator)
    {
        float left = 1f - (Time.time - _start) / RiseSeconds;
        if (renderer == null || animator == null) return false;
        animator.enabled = false;
        renderer.sprite = _frames[Mathf.Clamp(Mathf.RoundToInt(left * (_frames.Count - 1)), 0, _frames.Count - 1)];
        return left > 0f;
    }

    internal void Stop() => Active = false;
}
