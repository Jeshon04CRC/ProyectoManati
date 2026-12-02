using UnityEngine;

/// <summary>Oscillates a light or other transform around its starting orientation for an underwater effect.</summary>
public class OndasSubmarinas : MonoBehaviour
{
    [Header("Motion settings")]
    [Tooltip("Base angular oscillation rate in radians per second.")]
    public float velocidad = 0.5f;
    [Tooltip("Maximum angular offset in degrees along each oscillating axis.")]
    public float fuerza = 20f;

    private Quaternion initialRotation;

    void Start()
    {
        initialRotation = transform.rotation;
    }

    void Update()
    {
        float pitch = Mathf.Sin(Time.time * velocidad) * fuerza;
        float yaw = Mathf.Cos(Time.time * velocidad * 0.8f) * fuerza;
        transform.rotation = initialRotation * Quaternion.Euler(pitch, yaw, 0);
    }
}
