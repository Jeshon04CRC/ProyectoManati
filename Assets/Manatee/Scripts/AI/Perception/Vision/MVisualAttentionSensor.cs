using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Simulated eyesight of the manatee: lists every active <see cref="MVisualInterest"/> that is inside the sight
/// range, inside the field of view and not occluded by an obstacle.
/// </summary>
/// <remarks>
/// <see cref="MHeadGazeController"/> calls <see cref="ScanVisible"/> once per decision and turns
/// <see cref="Detections"/> into observations. Occlusion uses raycasts in the sensor's own physics scene, ignoring
/// colliders that belong to the animal itself.
/// </remarks>
[DisallowMultipleComponent]
public sealed class MVisualAttentionSensor : MonoBehaviour
{
    /// <summary>Eye transform: rays start here and its forward axis is the centre of the field of view.</summary>
    public Transform eyes;

    /// <summary>Root of the manatee hierarchy. Colliders under it never block sight.</summary>
    public Transform animalRoot;

    /// <summary>Full horizontal and vertical field of view in degrees.</summary>
    [Range(5f, 170f)] public float horizontalFov = 100f, verticalFov = 70f;

    /// <summary>Degrees removed from each edge of the field of view before a point counts as visible.</summary>
    [Tooltip("Inset on each edge for acquisition.")]
    [Range(0f, 10f)] public float acquisitionInset = 2f;

    /// <summary>Maximum sight distance in metres.</summary>
    [Min(.1f)] public float range = 12f;

    /// <summary>End of the "near" distance band in metres (used for gizmos).</summary>
    [Min(.2f)] public float nearEnd = 4f;

    /// <summary>End of the "middle" distance band in metres (used for gizmos).</summary>
    [Min(.3f)] public float middleEnd = 8f;

    /// <summary><see cref="nearEnd"/> clamped to a valid fraction of <see cref="range"/>.</summary>
    public float Near => Mathf.Clamp(nearEnd, .05f, range * .8f);

    /// <summary><see cref="middleEnd"/> clamped between <see cref="Near"/> and <see cref="range"/>.</summary>
    public float Middle => Mathf.Clamp(middleEnd, Near + .01f, range * .95f);

    /// <summary>Layers of the colliders that mark interest points.</summary>
    public LayerMask interestLayers = 1 << 2;

    /// <summary>Layers whose solid colliders block sight.</summary>
    public LayerMask obstacleLayers = (1 << 0) | (1 << 3) | (7 << 6);

    /// <summary>Trigger colliders on these layers also block sight; other triggers are ignored.</summary>
    [Tooltip("Trigger walls on these layers block sight. Other volume triggers are ignored.")]
    public LayerMask opaqueTriggerLayers;

    /// <summary>Draws the field of view and the last sight rays when the object is selected.</summary>
    public bool showGizmos = true;

    readonly List<MVisualInterest> detections = new List<MVisualInterest>();

    /// <summary>Interest points that were visible during the last <see cref="ScanVisible"/> call.</summary>
    public IReadOnlyList<MVisualInterest> Detections => detections;

    RaycastHit[] hits = new RaycastHit[16];
    Collider[] eyeOverlaps = new Collider[8];
    readonly List<(Vector3 end, bool clear)> rays = new List<(Vector3, bool)>();
    Vector3 lastOrigin;

    /// <summary>Converts a direction to yaw (x) and pitch (y) angles in degrees.</summary>
    /// <param name="v">Direction expressed in the reference frame (forward = +Z).</param>
    public static Vector2 Angles(Vector3 v)
    {
        return new Vector2(Mathf.Atan2(v.x, v.z), Mathf.Atan2(v.y, Mathf.Sqrt(v.x * v.x + v.z * v.z))) * Mathf.Rad2Deg;
    }

    /// <summary>Refreshes <see cref="Detections"/> with every currently visible interest point.</summary>
    /// <remarks>Returns an empty list when the eyes are inside an obstacle.</remarks>
    public void ScanVisible()
    {
        rays.Clear();
        detections.Clear();
        lastOrigin = eyes.position;
        if (EyesInsideObstacle()) return;
        foreach (var point in MVisualInterest.Active)
        {
            if (!point || point.gameObject.scene != gameObject.scene || !point.available ||
                !point.visibilityCollider || !point.visibilityCollider.enabled ||
                !point.visibilityCollider.gameObject.activeInHierarchy) continue;
            if (Visible(point)) detections.Add(point);
        }
    }

    /// <summary>True when the eye position lies inside a solid obstacle or an opaque trigger.</summary>
    /// <remarks>PhysX rays do not report the collider that contains their origin, so this is checked separately.</remarks>
    bool EyesInsideObstacle()
    {
        PhysicsScene physics = gameObject.scene.GetPhysicsScene();
        int count;
        while ((count = physics.OverlapSphere(lastOrigin, .001f, eyeOverlaps, obstacleLayers | opaqueTriggerLayers,
                   QueryTriggerInteraction.Collide)) == eyeOverlaps.Length)
            Array.Resize(ref eyeOverlaps, eyeOverlaps.Length * 2);
        for (int i = 0; i < count; i++)
        {
            var hit = eyeOverlaps[i];
            if (!hit.transform.IsChildOf(animalRoot) &&
                (!hit.isTrigger || ((1 << hit.gameObject.layer) & opaqueTriggerLayers) != 0)) return true;
        }
        return false;
    }

    /// <summary>Checks layer, range, field of view and line of sight for one interest point.</summary>
    /// <returns><c>true</c> when the ray reaches the point's collider before any blocker.</returns>
    bool Visible(MVisualInterest point)
    {
        Collider surface = point.visibilityCollider;
        if (((1 << surface.gameObject.layer) & interestLayers.value) == 0) return false;
        Vector3 delta = point.Position - eyes.position;
        float distance = delta.magnitude;
        if (distance < .001f || distance > range) return false;
        Vector2 angle = Angles(eyes.InverseTransformDirection(delta));
        if (Mathf.Abs(angle.x) > Mathf.Max(0f, horizontalFov * .5f - acquisitionInset) ||
            Mathf.Abs(angle.y) > Mathf.Max(0f, verticalFov * .5f - acquisitionInset)) return false;

        Vector3 direction = delta / distance;
        PhysicsScene physics = gameObject.scene.GetPhysicsScene();
        int count;
        int layers = interestLayers | obstacleLayers | opaqueTriggerLayers;
        while ((count = physics.Raycast(eyes.position, direction, hits, distance + .001f,
                   layers, QueryTriggerInteraction.Collide)) == hits.Length)
            Array.Resize(ref hits, hits.Length * 2);
        float targetHit = float.PositiveInfinity, blocker = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            Collider hit = hits[i].collider;
            if (hit.transform.IsChildOf(animalRoot)) continue;
            if (hit == surface) targetHit = hits[i].distance;
            else if (!hit.isTrigger || ((1 << hit.gameObject.layer) & opaqueTriggerLayers) != 0 ||
                hit.GetComponentInParent<MVisualInterest>())
                blocker = Mathf.Min(blocker, hits[i].distance);
        }
        bool clear = targetHit < blocker;
        if (showGizmos)
            rays.Add((lastOrigin + direction * Mathf.Min(distance, Mathf.Min(targetHit, blocker)), clear));
        return clear;
    }

    /// <summary>Draws the near/middle/far field-of-view shells and, in Play mode, the last sight rays (green = clear, red = blocked).</summary>
    void OnDrawGizmosSelected()
    {
        if (!showGizmos || !eyes) return;
        foreach (float radius in new[] { Near, Middle, range })
        {
            Gizmos.color = radius == Near ? Color.green : radius == Middle ? Color.yellow : Color.cyan;
            for (int side = -1; side <= 1; side += 2)
            {
                DrawEdge(side, true, radius);
                DrawEdge(side, false, radius);
            }
        }
        if (!Application.isPlaying) return;
        foreach (var ray in rays)
        {
            Gizmos.color = ray.clear ? Color.green : Color.red;
            Gizmos.DrawLine(lastOrigin, ray.end);
        }
    }

    /// <summary>Draws one edge of the field-of-view frustum at the given radius.</summary>
    void DrawEdge(int side, bool horizontal, float radius)
    {
        Vector3 previous = eyes.position;
        for (int i = 0; i <= 16; i++)
        {
            float t = i / 8f - 1f;
            float yaw = horizontal ? horizontalFov * t : horizontalFov * side;
            float pitch = horizontal ? verticalFov * side : verticalFov * t;
            Vector3 end = eyes.position + eyes.rotation * Quaternion.Euler(-pitch * .5f, yaw * .5f, 0f) * Vector3.forward * radius;
            Gizmos.DrawLine(previous, end);
            previous = end;
        }
        Gizmos.DrawLine(previous, eyes.position);
    }
}
