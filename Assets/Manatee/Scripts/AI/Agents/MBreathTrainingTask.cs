using System;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// Breathing task embedded in the locomotion agent: places an air goal under the water surface, guides the
/// ascent and hands over to <see cref="MBreathVisual"/> for the breathing animation.
/// </summary>
/// <remarks>The goal is a lower trigger (<c>BreathSurface</c>) just under the surface. While the task is pending the
/// policy observes the breathing column position instead of the normal target.</remarks>
[Serializable]
public sealed class MBreathTrainingTask
{
    /// <summary>Radius of the visible breathing marker.</summary>
    const float MarkerRadius = 0.6f;
    /// <summary>Horizontal distance at which the ascent becomes mostly vertical.</summary>
    const float ApproachRadius = 0.9f;

    /// <summary>Horizontal trigger just under the water surface. Found automatically as <c>BreathSurface</c> when empty.</summary>
    [Tooltip("Horizontal trigger below Surface. If unassigned, looks for BreathSurface beside Surface.")]
    [SerializeField] BoxCollider lowerSurface;
    /// <summary>Fraction of episodes that include a breathing stop.</summary>
    [Tooltip("Fraction of episodes that include a breathing stop when BreathSurface is valid.")]
    [SerializeField, Range(0f, 1f)] float episodeProbability = 0.25f;
    /// <summary>Reward per metre climbed towards the surface.</summary>
    [SerializeField, Min(0f)] float ascentRewardPerMetre = 0.22f;
    /// <summary>Reward for reaching the breathing waypoint.</summary>
    [SerializeField, Min(0f)] float waypointReward = 0.25f;

    BoxCollider contactSurface;
    MBreathVisual activeBreath;
    GameObject marker;
    bool ownsMarker;
    GameObject hiddenTarget;
    float verticalRadius;

    /// <summary>Fraction of episodes with a breathing stop.</summary>
    internal float EpisodeProbability => episodeProbability;
    internal float AscentRewardPerMetre => ascentRewardPerMetre;
    internal float WaypointReward => waypointReward;
    /// <summary>True while the manatee swims towards the breathing point.</summary>
    internal bool IsSeeking { get; private set; }
    /// <summary>True while the breathing animation owns the body.</summary>
    internal bool IsBreathing => !ReferenceEquals(activeBreath, null);
    /// <summary>True while seeking or breathing.</summary>
    internal bool IsPending => IsSeeking || IsBreathing;
    /// <summary>World position of the breathing waypoint.</summary>
    internal Vector3 ApproachPosition { get; private set; }
    /// <summary>True when the ascent uses a vertical column around the waypoint.</summary>
    internal bool DirectAscent => verticalRadius > 0f;

    /// <summary>0..1 weight that turns steering and effort into a vertical ascent near the column.</summary>
    internal float VerticalFocus(Vector3 from)
    {
        if (!IsSeeking || !DirectAscent) return 0f;
        Vector3 delta = ApproachPosition - from;
        return AscentFocus(new Vector2(delta.x, delta.z).magnitude, verticalRadius);
    }

    /// <summary>Ascent weight from horizontal distance to the column.</summary>
    internal static float AscentFocus(float horizontalDistance, float radius)
    {
        if (radius <= 0f) return 0f;
        return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius * 0.35f, radius * 1.15f, horizontalDistance));
    }

    /// <summary>Goal position observed by the policy while breathing is pending.</summary>
    internal Vector3 PolicyPosition(Vector3 from)
    {
        Vector3 above = new Vector3(from.x, ApproachPosition.y, from.z);
        return Vector3.Lerp(ApproachPosition, above, VerticalFocus(from));
    }

    /// <summary>Finds the breathing trigger, using the assigned one or a <c>BreathSurface</c> sibling of the surface.</summary>
    internal BoxCollider ResolveSurface(MBreathVisual breath)
    {
        if (!breath || !breath.isActiveAndEnabled || !breath.WaterSurface) return null;
        Transform surface = breath.WaterSurface;
        if (IsLowerTrigger(lowerSurface, surface.position.y)) return lowerSurface;
        Transform sibling = surface.parent ? surface.parent.Find("BreathSurface") : null;
        BoxCollider lower = sibling ? sibling.GetComponent<BoxCollider>() : null;
        return IsLowerTrigger(lower, surface.position.y) ? lower : null;
    }

    /// <summary>True when a collider is a horizontal trigger just below the water height.</summary>
    static bool IsLowerTrigger(BoxCollider collider, float waterHeight) =>
        collider && collider.isTrigger && collider.enabled && collider.gameObject.activeInHierarchy &&
        collider.bounds.max.y < waterHeight;

    /// <summary>Chooses a reachable breathing waypoint for this episode and shows the marker.</summary>
    internal bool Prepare(BoxCollider lower, Transform surface, Transform target, Collider hull, Rigidbody body,
        Vector3 origin, Quaternion rotation, BoxCollider arena, int lesson, Func<Vector3, Vector3, float, bool> clearPath,
        bool nearSwimmer = false, float columnRadius = 0f)
    {
        if (!hull || !hull.enabled) return false;
        Bounds region = lower.bounds;
        float surfaceY = surface.position.y;
        float hullTop = hull.bounds.max.y - body.transform.position.y;
        float approachY = region.min.y - hullTop + 0.2f;
        if (!nearSwimmer && approachY <= origin.y) return false;

        for (int i = 0; i < 32; i++)
        {
            Vector2 offset = columnRadius > 0f && i == 0 ? Vector2.zero :
                nearSwimmer ? NearbyOffset(i) :
                lesson == 0 ? Random.insideUnitCircle * 7f : LessonOffset(rotation, lesson);
            if (!nearSwimmer && lesson == 0 && offset.sqrMagnitude < 2.25f) continue;
            Vector3 column = new Vector3(origin.x + offset.x, region.center.y, origin.z + offset.y);
            if (arena && arena.enabled && !InsideFootprint(arena.bounds, column, ApproachRadius)) continue;
            if (!InsideFootprint(region, column, ApproachRadius) ||
                (lower.ClosestPoint(column) - column).sqrMagnitude > 0.0001f) continue;
            Vector3 approach = new Vector3(column.x, approachY, column.z);
            float hullRadius = Mathf.Min(hull.bounds.extents.x, hull.bounds.extents.z);
            float clearanceHeight = nearSwimmer ? surfaceY : region.max.y;
            if (!clearPath(origin, approach, hullRadius) ||
                !clearPath(approach, new Vector3(column.x, clearanceHeight, column.z), hullRadius)) continue;

            ApproachPosition = approach;
            verticalRadius = columnRadius;
            contactSurface = lower;
            ShowMarker(target, new Vector3(column.x, surfaceY, column.z));
            IsSeeking = true;
            if (target.gameObject.activeSelf)
            {
                hiddenTarget = target.gameObject;
                hiddenTarget.SetActive(false);
            }
            return true;
        }
        return false;
    }

    /// <summary>Spiral of candidate horizontal offsets near the swimmer.</summary>
    static Vector2 NearbyOffset(int attempt) =>
        attempt == 31 ? Vector2.zero : Random.insideUnitCircle * 2f;

    /// <summary>Horizontal offset of the waypoint for a breathing lesson.</summary>
    static Vector2 LessonOffset(Quaternion rotation, int lesson)
    {
        bool verticalLesson = lesson == 1;
        float bearing = verticalLesson ? 30f : 100f;
        float distance = verticalLesson ? Random.Range(0.25f, 0.85f) : Random.Range(1.5f, 4.5f);
        Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up).normalized;
        Vector3 direction = Quaternion.AngleAxis(Random.Range(-bearing, bearing), Vector3.up) * forward;
        return new Vector2(direction.x, direction.z) * distance;
    }

    /// <summary>True when a point lies inside the horizontal footprint of a box with a margin.</summary>
    static bool InsideFootprint(Bounds bounds, Vector3 point, float margin) =>
        point.x >= bounds.min.x + margin && point.x <= bounds.max.x - margin &&
        point.z >= bounds.min.z + margin && point.z <= bounds.max.z - margin;

    /// <summary>Uses an existing scene object as the visible breathing marker.</summary>
    internal void UseSceneMarker(MVisualInterest sceneMarker) => marker = sceneMarker.gameObject;

    /// <summary>Creates or moves the visible marker to the waypoint.</summary>
    void ShowMarker(Transform target, Vector3 position)
    {
        if (!marker)
        {
            marker = MVisualInterest.CreateMarker(target, "Breathe", MarkerRadius, new Color(0.18f, 0.8f, 1f)).gameObject;
            ownsMarker = true;
        }
        marker.transform.position = position;
        marker.SetActive(true);
    }

    /// <summary>True when the body touches the breathing trigger.</summary>
    internal bool AtLowerSurface(Rigidbody body, Collider hull)
    {
        Vector3 offset = body.position - ApproachPosition;
        float radius = DirectAscent ? verticalRadius : ApproachRadius;
        if (!hull || !hull.enabled || offset.x * offset.x + offset.z * offset.z > radius * radius ||
            !contactSurface || !contactSurface.enabled || !contactSurface.gameObject.activeInHierarchy)
            return false;
        return Physics.ComputePenetration(hull, body.position, body.rotation, contactSurface,
            contactSurface.transform.position, contactSurface.transform.rotation, out _, out _);
    }

    /// <summary>Starts the breathing animation.</summary>
    internal void BeginFloating(MBreathVisual breath)
    {
        activeBreath = breath;
        IsSeeking = false;
    }

    /// <summary>True while the breathing animation runs.</summary>
    internal bool CycleRunning => activeBreath && activeBreath.IsRunning;
    /// <summary>True after a full breath cycle.</summary>
    internal bool CycleCompleted => activeBreath && activeBreath.CompletedCycle;

    /// <summary>Cancels the task and hides the marker.</summary>
    internal void Reset()
    {
        if (activeBreath && activeBreath.IsTrainingBreath) activeBreath.ResetBreath();
        activeBreath = null;
        IsSeeking = false;
        contactSurface = null;
        verticalRadius = 0f;
        if (marker) marker.SetActive(false);
        if (hiddenTarget) hiddenTarget.SetActive(true);
        hiddenTarget = null;
    }

    /// <summary>Destroys the marker created by this task.</summary>
    internal void Dispose()
    {
        if (ownsMarker && marker) UnityEngine.Object.Destroy(marker);
    }
}
