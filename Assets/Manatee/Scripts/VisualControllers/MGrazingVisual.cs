using System;
using UnityEngine;

/// <summary>
/// Grazing overlay on the walk cycle: dips the torso and neck so the snout reaches the floor, chews, emits
/// grass fragments and raises <see cref="BitGrass"/> on each bite.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(45)]
public sealed class MGrazingVisual : MonoBehaviour
{
    /// <summary>Grazing state that provides the blend.</summary>
    [SerializeField] MBottomGrazing grazing;
    /// <summary>Visual root, neck bone and snout reference.</summary>
    [SerializeField] Transform visualPivot, neck, snout;
    /// <summary>Particles emitted on each bite.</summary>
    [SerializeField] ParticleSystem grassFragments;
    /// <summary>Gap kept between the snout and the floor.</summary>
    [SerializeField, Min(0f)] float snoutClearance = 0.055f;
    /// <summary>Maximum torso and neck dip (degrees) and neck forward travel (metres).</summary>
    [SerializeField, Range(0f, 30f)] float torsoDip = 18f;
    [SerializeField, Range(0f, 65f)] float neckDip = 46f;
    [SerializeField, Range(0f, 0.3f)] float neckTravel = 0.16f;
    /// <summary>Chewing rate.</summary>
    [SerializeField, Min(0.1f)] float bitesPerSecond = 1.7f;

    Quaternion baseTorso, baseNeck;
    Vector3 baseNeckPosition;
    float bitePhase;
    bool poseApplied;

    /// <summary>World position of the snout.</summary>
    internal Vector3 SnoutPosition => snout.position;
    /// <summary>Optional filter that decides whether a floor point can be bitten.</summary>
    internal Func<Vector3, bool> CanBiteAt { get; set; }
    /// <summary>Raised on each bite with the contact point and the bite duration.</summary>
    internal event Action<Vector3, float> BitGrass;

    /// <summary>Caches the rest pose.</summary>
    void Awake()
    {
        if (!grazing || !visualPivot || !neck || !snout || !snout.IsChildOf(neck))
        {
            Debug.LogError("MGrazingVisual needs the grazing motor and the snout bones.", this);
            enabled = false;
            return;
        }
    }

    /// <summary>Resets the bite phase.</summary>
    void OnEnable()
    {
        if (grassFragments) grassFragments.Play();
    }

    /// <summary>Switches the particle system (e.g. per lagoon).</summary>
    internal void UseFragments(ParticleSystem fragments)
    {
        if (fragments == grassFragments) return;
        if (grassFragments) grassFragments.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        grassFragments = fragments;
        if (isActiveAndEnabled && grassFragments) grassFragments.Play();
    }

    /// <summary>Restores the pose before the other visuals run.</summary>
    void Update() => Restore();

    /// <summary>Applies the dip and chewing.</summary>
    void LateUpdate()
    {
        float blend = grazing.Blend;
        if (blend <= 0f || !grazing.TryFloorBelow(snout.position, out Vector3 floor))
        {
            bitePhase = 0f;
            return;
        }

        baseTorso = visualPivot.localRotation;
        baseNeck = neck.localRotation;
        baseNeckPosition = neck.localPosition;
        poseApplied = true;

        float height = floor.y + snoutClearance;
        Vector3 right = grazing.transform.right;
        float chestPitch = PitchToHeight(visualPivot.position, snout.position, height);
        visualPivot.rotation = Quaternion.AngleAxis(Mathf.Clamp(chestPitch * 0.68f, 0f, torsoDip) * blend, right) *
            visualPivot.rotation;
        float muzzlePitch = Mathf.Clamp(PitchToHeight(neck.position, snout.position, height), -18f, neckDip);
        neck.rotation = Quaternion.AngleAxis(muzzlePitch * blend, right) * neck.rotation;

        bool hasContact = grazing.TryFloorBelow(snout.position, out Vector3 underMouth);
        if (hasContact) height = underMouth.y + snoutClearance;
        // The final correction offsets the walk cycle visually without moving the Rigidbody.
        float correction = Mathf.Clamp(height - snout.position.y, -neckTravel, neckTravel);
        neck.position += Vector3.up * (correction * blend * blend);
        bool mouthAtGrass = grazing.IsGrazing && blend > 0.72f &&
            Mathf.Abs(snout.position.y - height) <= 0.14f;
        if (CanBiteAt != null && (!mouthAtGrass || !hasContact || !CanBiteAt(underMouth)))
        {
            bitePhase = 0f;
            return;
        }
        Chew(blend, mouthAtGrass, hasContact, underMouth);
    }

    /// <summary>Pitch that brings the mouth to a height around a joint.</summary>
    static float PitchToHeight(Vector3 joint, Vector3 mouth, float height)
    {
        Vector3 span = mouth - joint;
        float length = span.magnitude;
        if (length < 0.001f) return 0f;
        return (Mathf.Asin(Mathf.Clamp(span.y / length, -1f, 1f)) -
            Mathf.Asin(Mathf.Clamp((height - joint.y) / length, -1f, 1f))) * Mathf.Rad2Deg;
    }

    /// <summary>Advances the bite cycle and raises bite events.</summary>
    void Chew(float blend, bool mouthAtGrass, bool hasContact, Vector3 contact)
    {
        float bite = bitePhase + bitesPerSecond * Time.deltaTime;
        bitePhase = Mathf.Repeat(bite, 1f);
        float chew = Mathf.Sin(2f * Mathf.PI * bitePhase) * blend * 1.25f;
        neck.rotation = Quaternion.AngleAxis(chew, Vector3.up) * neck.rotation;
        if (!mouthAtGrass || bite < 1f) return;
        if (hasContact) BitGrass?.Invoke(contact, Mathf.Floor(bite) / bitesPerSecond);
        if (!grassFragments) return;
        grassFragments.transform.position = snout.position + Vector3.up * 0.04f;
        grassFragments.Emit(7);
    }

    /// <summary>Restores the torso and neck.</summary>
    void Restore()
    {
        if (!poseApplied) return;
        visualPivot.localRotation = baseTorso;
        neck.localRotation = baseNeck;
        neck.localPosition = baseNeckPosition;
        poseApplied = false;
    }

    /// <summary>Restores the pose when disabled.</summary>
    void OnDisable()
    {
        Restore();
        if (grassFragments) grassFragments.Stop();
    }
}
