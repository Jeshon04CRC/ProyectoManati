using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Grazing on the bottom: while the manatee walks over a <see cref="MGrassPatch"/> with its snout on the
/// ground, it blends into the grazing pose and slows its walking speed.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MSwimMotor), typeof(MBottomContact))]
public sealed class MBottomGrazing : MonoBehaviour
{
    /// <summary>Snout transform used to probe the floor for grass.</summary>
    [SerializeField] Transform snout;
    /// <summary>Fraction of the normal walking speed while grazing.</summary>
    [SerializeField, Range(0.15f, 1f), Tooltip("Fraction of normal walking speed while grazing.")]
    float grazingSpeed = 0.50f;
    /// <summary>Seconds to blend into and out of the grazing state.</summary>
    [SerializeField, Min(0.1f)] float enterSeconds = 0.55f;
    [SerializeField, Min(0.1f)] float exitSeconds = 0.48f;

    MBottomContact floor;
    MUpwardPirouetteVisual pirouette;
    MBellyUpRestVisual rest;
    MProneRestVisual proneRest;
    MLettuceFeeding lettuce;
    ManateeLocomotionAgentBase locomotionAgent;
    Vector3 snoutProbe;
    float progress;
    bool directed;
    BoxCollider grazingArea;

    /// <summary>True while the snout is over grass during bottom walking.</summary>
    public bool IsGrazing { get; private set; }
    /// <summary>Smoothed 0..1 grazing blend used by <see cref="MGrazingVisual"/>.</summary>
    public float Blend => Mathf.SmoothStep(0f, 1f, progress);
    /// <summary>Multiplier applied to the walking speed by <see cref="MSwimMotor"/>.</summary>
    internal float SpeedScale => Mathf.Lerp(1f, grazingSpeed, Blend);

    /// <summary>Restricts grazing to <paramref name="area"/> when an activity directs it.</summary>
    internal void SetGrazingArea(bool externallyDirected, BoxCollider area = null)
    {
        directed = externallyDirected;
        grazingArea = area;
    }

    /// <summary>Caches the motor, contact, rest and feeding components.</summary>
    void Awake()
    {
        if (!snout)
        {
            Debug.LogError("MBottomGrazing needs the snout reference.", this);
            enabled = false;
            return;
        }
        floor = GetComponent<MBottomContact>();
        snoutProbe = transform.InverseTransformPoint(snout.position);
        pirouette = GetComponentInChildren<MUpwardPirouetteVisual>(true);
        rest = GetComponentInChildren<MBellyUpRestVisual>(true);
        proneRest = GetComponentInChildren<MProneRestVisual>(true);
        lettuce = GetComponent<MLettuceFeeding>();
        locomotionAgent = GetComponent<ManateeLocomotionAgentBase>();
    }

    /// <summary>Updates the grazing blend each physics step (called by the motor).</summary>
    internal void Tick(MSwimMotor motor, float dt)
    {
        if (!isActiveAndEnabled) return;
        bool targetTraining = locomotionAgent && locomotionAgent.isActiveAndEnabled &&
            !locomotionAgent.ExternalEvaluation && !locomotionAgent.TrainingActivityInProgress;
        bool otherMove = targetTraining ||
            (motor.BreathVisual && motor.BreathVisual.IsRunning) ||
            (pirouette && pirouette.IsPlaying) || (rest && rest.IsPlaying) ||
            (proneRest && proneRest.IsPlaying) || (lettuce && lettuce.IsPlaying);
        IsGrazing = !otherMove && (directed ? CanGrazeAt(motor, grazingArea) :
            motor.IsBottomWalking && motor.Smooth.x > 0.045f &&
            TryFloorBelow(SnoutProbe(motor), out Vector3 hit) && MGrassPatch.Contains(gameObject.scene, hit));
        progress = Mathf.MoveTowards(progress, IsGrazing ? 1f : 0f,
            dt / (IsGrazing ? enterSeconds : exitSeconds));
    }

    /// <summary>True when the snout is over <paramref name="patch"/>.</summary>
    internal bool CanGrazeAt(MSwimMotor motor, BoxCollider patch) => TryGetPatchContact(motor, patch, out _);

    /// <summary>Floor point under the snout inside <paramref name="patch"/>, if any.</summary>
    internal bool TryGetPatchContact(MSwimMotor motor, BoxCollider patch, out Vector3 contact)
    {
        contact = default;
        if (!isActiveAndEnabled || !patch || !patch.enabled || !patch.gameObject.activeInHierarchy ||
            !motor.IsBottomWalking || !TryFloorBelow(SnoutProbe(motor), out contact)) return false;
        return (patch.ClosestPoint(contact) - contact).sqrMagnitude < 0.0001f;
    }

    /// <summary>World position slightly in front of the snout used to probe the floor.</summary>
    internal Vector3 SnoutProbe(MSwimMotor motor) =>
        motor.Body.position + motor.Body.rotation * Vector3.Scale(snoutProbe, transform.lossyScale);

    /// <summary>Raycasts down from <paramref name="point"/> onto the walkable floor.</summary>
    internal bool TryFloorBelow(Vector3 point, out Vector3 contact)
    {
        contact = point;
        if (!floor || !gameObject.scene.GetPhysicsScene().Raycast(point + Vector3.up * 0.45f,
            Vector3.down, out RaycastHit hit, 2.6f, floor.floorLayers, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.normal.y < Mathf.Cos(floor.maxFloorSlope * Mathf.Deg2Rad)) return false;
        contact = hit.point;
        return true;
    }

    /// <summary>Leaves the grazing state immediately.</summary>
    internal void ResetGrazing()
    {
        IsGrazing = false;
        progress = 0f;
    }

    void OnDisable() => ResetGrazing();
}
