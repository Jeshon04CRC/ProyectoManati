using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Showcase camera: keeps the framing authored in the scene and gently turns/follows the manatee. Switches
/// between underwater and above-water fog depending on the camera height relative to the surface.
/// </summary>
[RequireComponent(typeof(Camera))]
public sealed class MManateeShowcaseCamera : MonoBehaviour
{
    /// <summary>Showcase controller (used to follow breathing trips).</summary>
    [SerializeField] MManateeShowcase showcase;
    /// <summary>Transform to follow.</summary>
    [SerializeField] Transform subject;
    /// <summary>Water surface that separates underwater and air fog.</summary>
    [SerializeField] Transform surface;
    /// <summary>Sun used as RenderSettings.sun while this camera is active.</summary>
    [SerializeField] Light sun;
    /// <summary>Maximum turn in degrees away from the authored framing.</summary>
    [Header("Follow from authored framing")]
    [SerializeField, Range(0f, 30f)] float maxTurn = 12f;
    /// <summary>Follow responsiveness.</summary>
    [SerializeField, Min(1f)] float followSpeed = 2f;
    /// <summary>Fog colours and underwater density.</summary>
    [Header("Fog")]
    [SerializeField] Color underwaterFog = new Color(0.116f, 0.42f, 0.47f);
    [SerializeField] Color airFog = new Color(0.62f, 0.76f, 0.79f);
    [SerializeField, Min(0f)] float underwaterFogDensity = 0.053f;

    Vector3 anchorPosition, subjectAtAnchor, followOffset, lastPosition;
    Quaternion anchorRotation, followTurn, lastRotation;
    bool needsSubjectAnchor;
    Color savedFog;
    float savedDensity;

    /// <summary>Saves the scene fog and selects this camera's lagoon.</summary>
    void OnEnable()
    {
        var scenarios = GetComponentInParent<MManateeShowcaseScenarios>();
        if (scenarios) scenarios.SelectForCamera(transform);
        CapturePlacement();
        if (sun && gameObject.scene == SceneManager.GetActiveScene()) RenderSettings.sun = sun;
        savedFog = RenderSettings.fogColor;
        savedDensity = RenderSettings.fogDensity;
    }

    /// <summary>Stores the authored camera pose relative to the subject.</summary>
    void CapturePlacement()
    {
        anchorPosition = lastPosition = transform.localPosition;
        anchorRotation = lastRotation = transform.localRotation;
        followOffset = Vector3.zero;
        followTurn = Quaternion.identity;
        needsSubjectAnchor = true;
    }

    /// <summary>Follows the subject and updates the fog.</summary>
    void LateUpdate()
    {
        // Editing the Transform during Play mode makes the visible position the new framing.
        if (PlacementWasEdited()) CapturePlacement();
        if (subject) FollowSubject();

        if (!surface) return;
        float level = surface.position.y;
        float submerged = Mathf.InverseLerp(level + 0.1f, level - 0.35f, transform.position.y);
        RenderSettings.fogColor = Color.Lerp(airFog, underwaterFog, submerged);
        RenderSettings.fogDensity = Mathf.Lerp(0.014f, underwaterFogDensity, submerged);
    }

    /// <summary>Eases position and rotation towards the subject.</summary>
    void FollowSubject()
    {
        Transform parent = transform.parent;
        Vector3 animalPosition = parent ? parent.InverseTransformPoint(subject.position) : subject.position;
        if (needsSubjectAnchor)
        {
            subjectAtAnchor = animalPosition;
            needsSubjectAnchor = false;
            return;
        }

        float smooth = 1f - Mathf.Exp(-followSpeed * Time.deltaTime);
        Vector3 displacement = animalPosition - subjectAtAnchor;
        displacement.y *= showcase && showcase.TakingAir ? 0.8f : 0.5f;
        followOffset = Vector3.Lerp(followOffset, displacement, smooth);
        Vector3 position = anchorPosition + followOffset;

        Vector3 originalSight = subjectAtAnchor - anchorPosition;
        Vector3 currentSight = animalPosition - position;
        Quaternion desiredTurn = Quaternion.identity;
        if (originalSight.sqrMagnitude > 0.01f && currentSight.sqrMagnitude > 0.01f)
            desiredTurn = Quaternion.RotateTowards(Quaternion.identity,
                Quaternion.FromToRotation(originalSight, currentSight), maxTurn);
        followTurn = Quaternion.Slerp(followTurn, desiredTurn, smooth);
        transform.SetLocalPositionAndRotation(position, followTurn * anchorRotation);
        lastPosition = transform.localPosition;
        lastRotation = transform.localRotation;
    }

    /// <summary>True when the camera was moved by hand since the last frame.</summary>
    bool PlacementWasEdited() =>
        (transform.localPosition - lastPosition).sqrMagnitude > 0.000001f ||
        Quaternion.Angle(transform.localRotation, lastRotation) > 0.1f;

    /// <summary>Restores the scene fog.</summary>
    void OnDisable()
    {
        if (!PlacementWasEdited())
            transform.SetLocalPositionAndRotation(anchorPosition, anchorRotation);
        RenderSettings.fogColor = savedFog;
        RenderSettings.fogDensity = savedDensity;
    }
}
