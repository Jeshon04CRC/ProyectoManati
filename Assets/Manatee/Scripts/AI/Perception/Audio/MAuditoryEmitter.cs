using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Simulated sound source. It emits timed acoustic events without any <c>AudioSource</c>; hearing is computed
/// from distance only by <see cref="MAuditorySensor"/>.
/// </summary>
public sealed class MAuditoryEmitter : MonoBehaviour
{
    /// <summary>Loudness at the source (0..1) and audible radius in metres.</summary>
    public float intensity = 1f, radius = 12f;
    /// <summary>Training label: how important it is to attend to this sound. Never used to decide audibility.</summary>
    [Range(0f, 1f)] public float relevance = 1f;
    /// <summary>Optional visible object that produced the sound, used to confirm it visually.</summary>
    public MVisualInterest visualSource;
    /// <summary>When set, only the animal with this root can hear the sound.</summary>
    public Transform listenerScope;
    /// <summary>Seconds left in the current event (0 when silent).</summary>
    public float Remaining => Mathf.Max(0f, expires - Time.fixedTime);
    /// <summary>Incremented on every <see cref="Emit"/> so listeners can tell new events apart.</summary>
    public int EventId { get; private set; }
    float expires;
    /// <summary>All enabled emitters.</summary>
    static readonly List<MAuditoryEmitter> active = new List<MAuditoryEmitter>();
    public static IReadOnlyList<MAuditoryEmitter> Active => active;
    void OnEnable() => active.Add(this);
    void OnDisable() => active.Remove(this);
    /// <summary>Starts a new sound event lasting <paramref name="seconds"/>.</summary>
    public void Emit(float seconds) { EventId++; expires = Time.fixedTime + Mathf.Max(0f, seconds); }
    /// <summary>Ends the current event immediately.</summary>
    public void StopSound() => expires = 0f;
    /// <summary>Draws the audible radius (cyan when relevant, grey otherwise).</summary>
    void OnDrawGizmosSelected()
    {
        Gizmos.color = relevance > .5f ? Color.cyan : Color.gray;
        Gizmos.DrawWireSphere(transform.position, Mathf.Max(0f, radius));
    }
}
