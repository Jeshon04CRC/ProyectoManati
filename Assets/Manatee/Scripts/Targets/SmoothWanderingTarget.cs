using UnityEngine;

/// <summary>
/// Invisible goal shared by the scripted scenes (VR experiment, showcase): it drifts slowly between random
/// waypoints inside <see cref="movementBounds"/> or follows a route of scene points. Agents read its
/// <see cref="Velocity"/> but never move it.
/// </summary>
[DefaultExecutionOrder(-300)]
public sealed class SmoothWanderingTarget : MonoBehaviour
{
    /// <summary>Box the target wanders in.</summary>
    public BoxCollider movementBounds;
    /// <summary>Optional route of scene points visited in order (overrides random waypoints).</summary>
    [Tooltip("Optional route of points placed in the scene, visited in order.")]
    public Transform[] route;
    /// <summary>Cruise speed in m/s.</summary>
    [Min(0.01f)] public float speed = 0.35f;
    /// <summary>Smoothing time (s) of position changes.</summary>
    [Min(0.01f)] public float smoothTime = 2f;
    /// <summary>Distance kept from the faces of the bounds.</summary>
    [Min(0f)] public float boundsMargin = 0.5f;
    /// <summary>Distance at which a waypoint counts as reached.</summary>
    [Min(0.01f)] public float waypointRadius = 0.4f;
    /// <summary>Current world velocity (observed by the agents as target velocity).</summary>
    public Vector3 Velocity { get; private set; }
    Vector3 waypoint, smoothingVelocity;
    int routeIndex;

    /// <summary>Picks the first waypoint.</summary>
    void OnEnable()
    {
        if (!movementBounds) { enabled = false; return; }
        RestartAt(transform.position);
    }

    /// <summary>Teleports the target and restarts its route.</summary>
    internal void RestartAt(Vector3 position)
    {
        transform.position = ClampPosition(position);
        smoothingVelocity = Velocity = Vector3.zero;
        routeIndex = -1;
        ChooseWaypoint();
    }

    /// <summary>World half-extents of the bounds minus the margin.</summary>
    Vector3 HalfSize()
    {
        Vector3 scale = movementBounds.transform.lossyScale;
        Vector3 size = movementBounds.size * 0.5f;
        return new Vector3(Mathf.Max(0, size.x - boundsMargin / Mathf.Max(0.001f, Mathf.Abs(scale.x))),
            Mathf.Max(0, size.y - boundsMargin / Mathf.Max(0.001f, Mathf.Abs(scale.y))),
            Mathf.Max(0, size.z - boundsMargin / Mathf.Max(0.001f, Mathf.Abs(scale.z))));
    }

    /// <summary>Clamps a position inside the bounds.</summary>
    Vector3 ClampPosition(Vector3 position)
    {
        Vector3 p = movementBounds.transform.InverseTransformPoint(position) - movementBounds.center;
        Vector3 half = HalfSize();
        return movementBounds.transform.TransformPoint(movementBounds.center + new Vector3(
            Mathf.Clamp(p.x, -half.x, half.x), Mathf.Clamp(p.y, -half.y, half.y), Mathf.Clamp(p.z, -half.z, half.z)));
    }

    /// <summary>Selects the next route point or a random waypoint.</summary>
    void ChooseWaypoint()
    {
        if (route != null && route.Length > 0)
        {
            if (routeIndex < 0)
            {
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < route.Length; i++)
                {
                    if (!route[i]) continue;
                    float distance = (route[i].position - transform.position).sqrMagnitude;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    routeIndex = i;
                }
            }
            else
            {
                for (int i = 0; i < route.Length; i++)
                {
                    routeIndex = (routeIndex + 1) % route.Length;
                    if (route[routeIndex]) break;
                }
            }
            if (routeIndex >= 0 && route[routeIndex])
            {
                waypoint = ClampPosition(route[routeIndex].position);
                return;
            }
        }
        Vector3 half = HalfSize();
        waypoint = movementBounds.transform.TransformPoint(movementBounds.center + new Vector3(
            Random.Range(-half.x, half.x), Random.Range(-half.y, half.y), Random.Range(-half.z, half.z)));
    }

    /// <summary>Moves smoothly towards the waypoint.</summary>
    void FixedUpdate()
    {
        if (!movementBounds) return;
        Vector3 before = transform.position;
        if (Vector3.Distance(before, waypoint) < waypointRadius) ChooseWaypoint();
        transform.position = ClampPosition(Vector3.SmoothDamp(before, waypoint, ref smoothingVelocity,
            Mathf.Max(0.01f, smoothTime), Mathf.Max(0.01f, speed), Time.fixedDeltaTime));
        Velocity = (transform.position - before) / Time.fixedDeltaTime;
    }
}
