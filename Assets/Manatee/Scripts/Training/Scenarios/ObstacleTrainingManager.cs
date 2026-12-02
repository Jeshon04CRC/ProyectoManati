using System;
using System.Collections.Generic;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// Obstacle-avoidance support for <see cref="MObstacleAvoidanceAgent"/>: validates the training setup, charges
/// the collision cost and decides whether a sampled target can be reached by swimming around obstacles.
/// </summary>
/// <remarks>
/// Reachability uses a voxel grid inside the water volume. Each free cell is a point where the body capsule fits
/// (sphere sweep with the body radius plus <see cref="clearancePadding"/>). A flood fill from the start position
/// marks the connected region, which is cached until the start position or the obstacles change.
/// </remarks>
[DisallowMultipleComponent]
public class ObstacleTrainingManager : MonoBehaviour
{
    /// <summary>Reward subtracted each time the body touches an obstacle.</summary>
    [Min(0)] public float contactCost = 0.5f;
    /// <summary>Extra clearance in metres added to the body radius when sweeping routes.</summary>
    [Min(0)] public float clearancePadding = 0.05f;
    /// <summary>Desired spacing in metres between connectivity samples.</summary>
    [Tooltip("Desired distance in world metres between connectivity samples.")]
    [Min(0.1f)] public float gridSpacing = 1f;
    /// <summary>Maximum number of grid cells; large volumes use a coarser grid to stay within it.</summary>
    [Tooltip("Grid memory budget. Large volumes use a coarser grid to stay within this limit.")]
    [Min(64)] public int maxGridNodes = 100000;
    CapsuleCollider bodyCapsule;
    MObstacleAvoidanceAgent routeAgent;
    bool reportedRouteIssue;
    readonly Dictionary<int, (Matrix4x4, Bounds, Mesh)> solids = new();
    readonly Dictionary<int, (Matrix4x4, Bounds, Mesh)> currentSolids = new();
    Bounds waterBounds;
    Matrix4x4 waterMatrix;
    int cachedMask, cachedBudget;
    float cachedSpacing, cellSize;
    Vector3 minPivotLocal, maxPivotLocal;
    Vector3 gridOrigin, floodOrigin;
    Vector3Int dimensions;
    bool[] reachable;
    /// <summary>When true, only targets hidden behind an obstacle (no direct line of sight) are accepted.</summary>
    public bool requireOccludedTarget;
    /// <summary>Layers used to label a blocking obstacle as "Low" (swim over) or "High" (swim around) in the statistics.</summary>
    public LayerMask lowStructures, highStructures;
    /// <summary>Draws the three ray-perception sensors (red = tagged hit, yellow = hit, green = clear).</summary>
    public bool showRayGizmos = true;
    /// <summary>Logs every ray's hit distance once per second (debugging aid).</summary>
    public bool logRayDistances;
    float clearance, nextLog;
    RayPerceptionSensorComponent3D[] sensors;
    Vector3 exitPoint, corridorDirection;
    /// <summary>True once <paramref name="position"/> is past the far side of the last blocking obstacle.</summary>
    public bool PassedBlocker(Vector3 position) => Vector3.Dot(position - exitPoint, corridorDirection) >= 0f;

    /// <summary>
    /// Checks behavior name, action count, decision requester, spawn box, body capsule and the three ray sensors.
    /// Throws a descriptive <see cref="InvalidOperationException"/> when anything is misconfigured.
    /// </summary>
    public void ValidateSetup(MObstacleAvoidanceAgent agent, Collider body, DecisionRequester requester)
    {
        var behavior = GetComponent<BehaviorParameters>();
        if (!agent) throw new InvalidOperationException("Assign MObstacleAvoidanceAgent.");
        if (!behavior) throw new InvalidOperationException("Add Behavior Parameters to PhysicsRoot.");
        string expectedName = agent.jointAuditoryPolicy ? MAuditoryAttentionController.BehaviorName :
            agent.CombinedPolicy ? "ManateeLearnedAttention" : "ManateeObstacleAvoidance";
        int expectedActions = agent.jointAuditoryPolicy ? MAuditoryAttentionController.ActionCount :
            agent.CombinedPolicy ? 7 : 5;
        if (behavior.BehaviorName != expectedName ||
            behavior.BrainParameters.ActionSpec.NumContinuousActions != expectedActions)
            throw new InvalidOperationException($"Configure {expectedName} with {expectedActions} continuous actions.");
        if (behavior.BrainParameters.ActionSpec.NumDiscreteActions != 0)
            throw new InvalidOperationException("Set the discrete action count to zero.");
        if (!requester) throw new InvalidOperationException("Add a Decision Requester.");
        if (!requester.enabled) throw new InvalidOperationException("Enable the Decision Requester.");
        if (!agent.targetSpawnBox) throw new InvalidOperationException("Assign TrainingTargetSpawnBox to Target Spawn Box.");
        if (agent.MaxStep != 0) throw new InvalidOperationException("Set Max Step to 0.");
        if (!body) throw new InvalidOperationException("Assign the manatee's physical collider.");
        if (!(body is CapsuleCollider capsule)) throw new InvalidOperationException("The manatee's physical collider must be a CapsuleCollider.");
        routeAgent = agent;
        bodyCapsule = capsule;
        ResolveVolume(agent.spawnWaterVolume);
        sensors = behavior.UseChildSensors ? GetComponentsInChildren<RayPerceptionSensorComponent3D>() :
            GetComponents<RayPerceptionSensorComponent3D>();
        if (sensors.Length != 3) throw new InvalidOperationException($"Expected three ray sensors and found {sensors.Length}.");
        if (agent.spawnObstacleLayers.value == 0) throw new InvalidOperationException("Spawn Obstacle Layers is empty.");
        if ((lowStructures.value & highStructures.value) != 0)
            throw new InvalidOperationException("Low Structures and High Structures must use different layers.");
        var names = new HashSet<string>();
        foreach (var sensor in sensors)
        {
            if (!names.Add(sensor.SensorName)) throw new InvalidOperationException($"Duplicate sensor name: {sensor.SensorName}.");
            if (sensor.RayLayerMask.value != agent.spawnObstacleLayers.value)
                throw new InvalidOperationException($"The Ray Layer Mask for {sensor.SensorName} must match Spawn Obstacle Layers.");
            if (sensor.DetectableTags == null || sensor.DetectableTags.Count == 0)
                throw new InvalidOperationException($"Assign Detectable Tags to {sensor.SensorName}.");
        }
    }

    /// <summary>Returns the water volume used for routes (spawn water volume, or the spawn box as fallback).</summary>
    BoxCollider ResolveVolume(BoxCollider water)
    {
        var volume = water ? water : routeAgent.targetSpawnBox;
        if (!volume) throw new InvalidOperationException("Assign Target Spawn Box for route validation.");
        if (!volume.enabled || !volume.gameObject.activeInHierarchy)
            throw new InvalidOperationException($"Activate the route validation volume '{volume.name}' and enable its BoxCollider.");
        return volume;
    }

    /// <summary>Logs the first route problem of the session as a warning.</summary>
    void ReportRouteIssue(BoxCollider volume, string reason)
    {
        if (reportedRouteIssue) return;
        reportedRouteIssue = true;
        string field = routeAgent.spawnWaterVolume ? "Spawn Water Volume" : "Target Spawn Box";
        Debug.LogWarning($"{field} '{volume.name}': {reason} Obstacle sweep radius: {clearance:F2} m.", this);
    }
    /// <summary>Explains which face of the volume the start position does not fit inside.</summary>
    void ReportStartOutside(BoxCollider volume, Vector3 start)
    {
        if (reportedRouteIssue) return;
        Matrix4x4 inverse = volume.transform.worldToLocalMatrix;
        Vector3 local = inverse.MultiplyPoint3x4(start);
        var detail = new System.Text.StringBuilder();
        for (int axis = 0; axis < 3; axis++)
        {
            Vector3 row = inverse.GetRow(axis);
            float missing = Mathf.Max(minPivotLocal[axis] - local[axis], local[axis] - maxPivotLocal[axis]);
            if (missing <= 0f || row.magnitude == 0f) continue;
            string face = (local[axis] < minPivotLocal[axis] ? "-" : "+") + "XYZ"[axis];
            detail.Append($" Local face {face} needs {missing / row.magnitude:F2} m of clearance.");
        }
        ReportRouteIssue(volume, $"The start position {start.ToString("F2")} (world space) does not fit inside the volume.{detail}");
    }
    /// <summary>
    /// Allowed pivot range inside the water box for the capsule at its starting pitch and any yaw.
    /// Projects both ends of the spine onto the six water planes, then adds the round caps.
    /// </summary>
    void PivotLimits(BoxCollider water, out Vector3 min, out Vector3 max)
    {
        Transform t = bodyCapsule.transform;
        int axis = bodyCapsule.direction;
        Vector3 scale = t.lossyScale;
        float radius = bodyCapsule.radius * Mathf.Max(Mathf.Abs(scale[(axis + 1) % 3]), Mathf.Abs(scale[(axis + 2) % 3]));
        float halfSpine = Mathf.Max(0f, bodyCapsule.height * Mathf.Abs(scale[axis]) * 0.5f - radius);
        Vector3 direction = axis == 0 ? t.right : axis == 1 ? t.up : t.forward;
        Vector3 center = t.TransformVector(bodyCapsule.center);
        Vector3 endA = center + direction * halfSpine, endB = center - direction * halfSpine;
        Matrix4x4 inverse = water.transform.worldToLocalMatrix;
        min = water.center - water.size * 0.5f;
        max = water.center + water.size * 0.5f;
        for (int i = 0; i < 3; i++)
        {
            Vector3 normal = inverse.GetRow(i);
            float horizontal = new Vector2(normal.x, normal.z).magnitude;
            float spanA = horizontal * new Vector2(endA.x, endA.z).magnitude;
            float spanB = horizontal * new Vector2(endB.x, endB.z).magnitude;
            float cap = (radius + clearancePadding) * normal.magnitude;
            min[i] += cap + Mathf.Max(spanA - normal.y * endA.y, spanB - normal.y * endB.y);
            max[i] -= cap + Mathf.Max(spanA + normal.y * endA.y, spanB + normal.y * endB.y);
        }
    }

    /// <summary>True when the body pivot can sit at <paramref name="point"/> without leaving the water volume.</summary>
    bool FitsWater(BoxCollider water, Vector3 point)
    {
        Vector3 p = water.transform.InverseTransformPoint(point);
        return p.x >= minPivotLocal.x && p.x <= maxPivotLocal.x &&
            p.y >= minPivotLocal.y && p.y <= maxPivotLocal.y &&
            p.z >= minPivotLocal.z && p.z <= maxPivotLocal.z;
    }
    /// <summary>True when the body fits in the water at <paramref name="point"/> without touching an obstacle.</summary>
    bool Free(Vector3 point, BoxCollider water, LayerMask mask) =>
        FitsWater(water, point) &&
        !Physics.CheckSphere(point, clearance, mask, QueryTriggerInteraction.Ignore);

    /// <summary>True when the body can sweep from <paramref name="a"/> to <paramref name="b"/> without hitting an obstacle.</summary>
    bool ClearSegment(Vector3 a, Vector3 b, LayerMask mask)
    {
        Vector3 delta = b - a;
        return delta.sqrMagnitude < 0.000001f || !Physics.SphereCast(a, clearance, delta.normalized,
            out _, delta.magnitude, mask, QueryTriggerInteraction.Ignore);
    }

    /// <summary>
    /// Rebuilds the grid when the volume, mask or obstacles changed. Called once per target sampling batch
    /// (after <c>Physics.SyncTransforms</c>), outside the sampling retry loop.
    /// </summary>
    public void PrepareRoutes(BoxCollider water, LayerMask mask)
    {
        water = ResolveVolume(water);
        Vector3 scale = bodyCapsule.transform.lossyScale;
        float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        float radius = bodyCapsule.transform.TransformVector(bodyCapsule.center).magnitude +
            Mathf.Max(bodyCapsule.height * 0.5f, bodyCapsule.radius) * maxScale + clearancePadding;
        PivotLimits(water, out Vector3 min, out Vector3 max);
        Bounds bounds = water.bounds;
        bool changed = !bounds.Equals(waterBounds) || waterMatrix != water.transform.localToWorldMatrix ||
            !Mathf.Approximately(radius, clearance) || cachedMask != mask.value ||
            cachedSpacing != gridSpacing || cachedBudget != maxGridNodes || min != minPivotLocal || max != maxPivotLocal;
        currentSolids.Clear();
        foreach (var collider in Physics.OverlapBox(bounds.center, bounds.extents, Quaternion.identity,
            mask, QueryTriggerInteraction.Ignore))
        {
            var state = (collider.transform.localToWorldMatrix, collider.bounds,
                collider is MeshCollider mesh ? mesh.sharedMesh : null);
            int id = collider.GetInstanceID();
            currentSolids[id] = state;
            if (!solids.TryGetValue(id, out var previous) || !previous.Equals(state)) changed = true;
        }
        if (!changed && solids.Count == currentSolids.Count) return;
        solids.Clear();
        foreach (var pair in currentSolids) solids.Add(pair.Key, pair.Value);
        waterBounds = bounds;
        waterMatrix = water.transform.localToWorldMatrix;
        clearance = radius;
        minPivotLocal = min;
        maxPivotLocal = max;
        cachedMask = mask.value;
        cachedSpacing = gridSpacing;
        cachedBudget = maxGridNodes;
        InvalidateRoutes();
        if (min.x > max.x || min.y > max.y || min.z > max.z)
            ReportRouteIssue(water, "The volume is too small for the manatee and its clearance margin.");
    }

    /// <summary>Forces the route grid to be rebuilt on the next sampling batch.</summary>
    [ContextMenu("Invalidate route cache")]
    public void InvalidateRoutes()
    {
        reachable = null;
        reportedRouteIssue = false;
    }

    /// <summary>Flat array index of a grid cell.</summary>
    int Index(int x, int y, int z) => (z * dimensions.y + y) * dimensions.x + x;
    /// <summary>World position of a grid cell centre.</summary>
    Vector3 Position(Vector3Int p) => gridOrigin + (Vector3)p * cellSize;

    /// <summary>Connects an endpoint to any of the eight surrounding reachable grid centres with a swept segment.</summary>
    bool Connect(Vector3 point, BoxCollider water, LayerMask mask, Queue<Vector3Int> seeds)
    {
        Vector3Int lower = Vector3Int.FloorToInt((point - gridOrigin) / cellSize);
        for (int z = lower.z; z <= lower.z + 1; z++)
        for (int y = lower.y; y <= lower.y + 1; y++)
        for (int x = lower.x; x <= lower.x + 1; x++)
        {
            if (x < 0 || y < 0 || z < 0 || x >= dimensions.x || y >= dimensions.y || z >= dimensions.z) continue;
            int index = Index(x, y, z);
            var p = new Vector3Int(x, y, z);
            if (seeds == null && !reachable[index]) continue;
            if (seeds != null && !Free(Position(p), water, mask)) continue;
            if (!ClearSegment(point, Position(p), mask)) continue;
            if (seeds == null) return true;
            reachable[index] = true;
            seeds.Enqueue(p);
        }
        return false;
    }

    /// <summary>Six face neighbours used by the flood fill.</summary>
    static readonly Vector3Int[] Directions = { Vector3Int.left, Vector3Int.right, Vector3Int.down,
        Vector3Int.up, new Vector3Int(0, 0, -1), new Vector3Int(0, 0, 1) };

    /// <summary>Flood-fills the free cells reachable from <paramref name="from"/>.</summary>
    void BuildConnectedRegion(Vector3 from, BoxCollider water, LayerMask mask)
    {
        cellSize = Mathf.Max(0.1f, gridSpacing);
        do
        {
            dimensions = Vector3Int.Max(Vector3Int.one, Vector3Int.CeilToInt(waterBounds.size / cellSize));
            if ((long)dimensions.x * dimensions.y * dimensions.z <= Mathf.Max(64, maxGridNodes)) break;
            cellSize *= 1.25f;
        } while (true);
        gridOrigin = waterBounds.center - ((Vector3)dimensions - Vector3.one) * (cellSize * 0.5f);
        floodOrigin = from;
        reachable = new bool[dimensions.x * dimensions.y * dimensions.z];
        var blocked = new bool[reachable.Length];
        var queue = new Queue<Vector3Int>();
        Connect(from, water, mask, queue);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var direction in Directions)
            {
                var next = current + direction;
                if (next.x < 0 || next.y < 0 || next.z < 0 || next.x >= dimensions.x ||
                    next.y >= dimensions.y || next.z >= dimensions.z) continue;
                int index = Index(next.x, next.y, next.z);
                if (reachable[index] || blocked[index]) continue;
                Vector3 position = Position(next);
                if (!Free(position, water, mask)) { blocked[index] = true; continue; }
                if (!ClearSegment(Position(current), position, mask)) continue;
                reachable[index] = true;
                queue.Enqueue(next);
            }
        }
    }

    /// <summary>True when the manatee can swim from <paramref name="from"/> to <paramref name="to"/> (direct sweep or through the cached grid).</summary>
    public bool HasRoute(Vector3 from, Vector3 to, BoxCollider water, LayerMask mask)
    {
        water = ResolveVolume(water);
        if (!FitsWater(water, from))
        {
            ReportStartOutside(water, from);
            return false;
        }
        if (!FitsWater(water, to))
        {
            ReportRouteIssue(water, "This candidate is too close to the volume boundary for the manatee to fit.");
            return false;
        }
        if (Physics.CheckSphere(from, clearance, mask, QueryTriggerInteraction.Ignore) ||
            Physics.CheckSphere(to, clearance, mask, QueryTriggerInteraction.Ignore)) return false;
        if (requireOccludedTarget && !Physics.Linecast(from, to, mask, QueryTriggerInteraction.Ignore)) return false;
        if (ClearSegment(from, to, mask)) return true;
        if (reachable == null || !from.Equals(floodOrigin)) BuildConnectedRegion(from, water, mask);
        if (Connect(to, water, mask, null)) return true;
        ReportRouteIssue(water, "No route to this candidate was found inside the volume. Check that the manatee can fit between the volume boundary and the obstacles.");
        return false;
    }
    /// <summary>Returns "Low", "High" or null for the obstacle crossing the straight line between both points, and stores its exit point.</summary>
    public string BlockerCategory(Vector3 from, Vector3 to, LayerMask mask)
    {
        if (!Physics.Linecast(from, to, out var hit, mask, QueryTriggerInteraction.Ignore)) return null;
        int layer = 1 << hit.collider.gameObject.layer;
        corridorDirection = (to - from).normalized;
        if (!hit.collider.Raycast(new Ray(to, -corridorDirection), out var farHit, Vector3.Distance(from, to))) return null;
        exitPoint = farHit.point;
        return (layer & lowStructures.value) != 0 ? "Low" : (layer & highStructures.value) != 0 ? "High" : null;
    }

    /// <summary>Draws the last ray-perception outputs.</summary>
    void OnDrawGizmosSelected()
    {
        if (!showRayGizmos || sensors == null) return;
        foreach (var sensor in sensors)
        {
            var rays = sensor.RaySensor?.RayPerceptionOutput?.RayOutputs;
            if (rays == null) continue;
            foreach (var ray in rays)
            {
                Vector3 end = Vector3.Lerp(ray.StartPositionWorld, ray.EndPositionWorld, ray.HitFraction);
                Gizmos.color = ray.HitTaggedObject ? Color.red : ray.HasHit ? Color.yellow : Color.green;
                Gizmos.DrawLine(ray.StartPositionWorld, end);
                if (ray.HasHit) Gizmos.DrawWireSphere(end, 0.08f);
            }
        }
    }

    /// <summary>Optional once-per-second log of ray distances.</summary>
    void Update()
    {
        if (!logRayDistances || sensors == null || Time.unscaledTime < nextLog) return;
        nextLog = Time.unscaledTime + 1f;
        foreach (var sensor in sensors)
        {
            var rays = sensor.RaySensor?.RayPerceptionOutput?.RayOutputs;
            if (rays == null) continue;
            var message = new System.Text.StringBuilder(sensor.SensorName);
            foreach (var ray in rays)
                message.Append(ray.HasHit ? $" | {ray.HitGameObject?.name} {ray.HitFraction * ray.ScaledRayLength:F2} m" : " | clear");
            Debug.Log(message.ToString(), this);
        }
    }
}
