using UnityEngine;

/// <summary>
/// Simulated hearing: picks the loudest active <see cref="MAuditoryEmitter"/> in range for this animal.
/// </summary>
/// <remarks>Loudness = intensity × (1 − distance / radius)². Sounds below <see cref="threshold"/> are ignored.</remarks>
public sealed class MAuditorySensor : MonoBehaviour
{
    /// <summary>Listening position and root of the animal (used to filter emitters scoped to another animal).</summary>
    public Transform ears, animalRoot;
    /// <summary>Minimum loudness (0..1) for a sound to be heard.</summary>
    [Min(0f)] public float threshold = .02f;
    /// <summary>Loudest sound heard during the last <see cref="Scan"/>, or null.</summary>
    public MAuditoryEmitter Heard { get; private set; }
    /// <summary>Loudness (0..1) of <see cref="Heard"/>.</summary>
    public float Loudness { get; private set; }
    /// <summary>Updates <see cref="Heard"/> and <see cref="Loudness"/> from all active emitters in this scene.</summary>
    public void Scan()
    {
        Heard = null; Loudness = 0f;
        foreach (var source in MAuditoryEmitter.Active)
        {
            if (!source || source.Remaining <= 0f || source.gameObject.scene != gameObject.scene ||
                (source.listenerScope && source.listenerScope != animalRoot)) continue;
            float distance = Vector3.Distance(ears.position, source.transform.position);
            if (source.radius <= 0f || distance > source.radius) continue;
            float loudness = Mathf.Clamp01(source.intensity) * Mathf.Pow(1f - distance / source.radius, 2f);
            // Admission depends on acoustics, never the training relevance label.
            if (loudness < threshold || loudness <= Loudness) continue;
            Heard = source; Loudness = loudness;
        }
    }
    /// <summary>Draws the ears and a line to the sound currently heard.</summary>
    void OnDrawGizmosSelected()
    {
        if (!ears) return;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(ears.position, .25f);
        if (Heard) Gizmos.DrawLine(ears.position, Heard.transform.position);
    }
}
