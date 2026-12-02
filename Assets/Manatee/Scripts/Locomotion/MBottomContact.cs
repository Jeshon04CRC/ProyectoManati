using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tracks the floor contacts that can support bottom walking: colliders on <see cref="floorLayers"/> whose
/// contact normal is within <see cref="maxFloorSlope"/> of vertical. Walls and steep surfaces are ignored.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class MBottomContact : MonoBehaviour
{
    /// <summary>Physics layers whose colliders can support the manatee (use the Floor layer for the training floor).</summary>
    public LayerMask floorLayers;
    /// <summary>Steepest walkable slope in degrees.</summary>
    [Range(0f, 80f)] public float maxFloorSlope = 45f;
    /// <summary>Keeps the most upward-facing contact normal for each collider.</summary>
    struct Support
    {
        public Vector3 normal;
        public float time;
        public Vector3 bodyPosition, surfacePosition;
    }
    readonly Dictionary<Collider, Support> supports = new Dictionary<Collider, Support>(8);
    readonly List<Collider> expired = new List<Collider>(8);
    readonly RaycastHit[] floorHits = new RaycastHit[8];
    Rigidbody body;
    CapsuleCollider capsule;
    /// <summary>Minimum Y of a walkable contact normal.</summary>
    float MinimumFloorNormalY => Mathf.Cos(Mathf.Clamp(maxFloorSlope, 0f, 80f) * Mathf.Deg2Rad);

    /// <summary>Caches the Rigidbody and capsule.</summary>
    void Awake()
    {
        body = GetComponent<Rigidbody>();
        capsule = GetComponent<CapsuleCollider>();
    }

    /// <summary>Distance from the bottom of the capsule to the walkable floor below, if within <paramref name="maxDistance"/>.</summary>
    internal bool TryGetFloorDistance(float maxDistance, out float distance)
    {
        distance = maxDistance;
        if (!isActiveAndEnabled || !capsule || !capsule.enabled || capsule.isTrigger || floorLayers.value == 0)
            return false;

        int axis = capsule.direction;
        Vector3 scale = capsule.transform.lossyScale;
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale[(axis + 1) % 3]),
            Mathf.Abs(scale[(axis + 2) % 3]));
        if (radius <= 0f) return false;
        Vector3 halfAxis = Vector3.zero;
        halfAxis[axis] = Mathf.Max(0f, capsule.height * Mathf.Abs(scale[axis]) * 0.5f - radius);
        halfAxis = body.rotation * halfAxis;
        Vector3 center = body.position + body.rotation * Vector3.Scale(capsule.center, scale);

        // A slightly smaller sweep still detects the floor within
        // the physics collider's contact margin.
        float inset = Mathf.Min(0.02f, radius * 0.1f);
        float minimumY = MinimumFloorNormalY;
        int count = gameObject.scene.GetPhysicsScene().CapsuleCast(center + halfAxis, center - halfAxis,
            radius - inset, Vector3.down, floorHits, maxDistance + inset / minimumY,
            floorLayers, QueryTriggerInteraction.Ignore);
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = floorHits[i];
            if (!Allowed(hit.collider) || hit.collider.attachedRigidbody == body || hit.distance <= 0f ||
                hit.normal.y < minimumY || hit.point.y > body.worldCenterOfMass.y)
                continue;

            float clearance = Mathf.Max(0f, hit.distance - inset / hit.normal.y);
            if (clearance > distance) continue;
            distance = clearance;
            found = true;
        }
        return found;
    }

    /// <summary>True when a stored contact is still fresh and valid.</summary>
    bool Current(Collider collider, Support support)
    {
        return Allowed(collider) && (Time.fixedTime - support.time <= Time.fixedDeltaTime * 2.1f ||
            (body && body.IsSleeping() &&
             (body.position - support.bodyPosition).sqrMagnitude < 0.0001f &&
             (collider.transform.position - support.surfacePosition).sqrMagnitude < 0.0001f));
    }
    /// <summary>Drops stale contacts.</summary>
    void FixedUpdate()
    {
        expired.Clear();
        foreach (var pair in supports)
            if (!Current(pair.Key, pair.Value)) expired.Add(pair.Key);
        for (int i = 0; i < expired.Count; i++) supports.Remove(expired[i]);
    }
    /// <summary>Checks that the collider remains available and belongs to a floor layer.</summary>
    bool Allowed(Collider c)
    {
        return c && c.enabled && c.gameObject.activeInHierarchy &&
            (floorLayers.value & (1 << c.gameObject.layer)) != 0;
    }

    /// <summary>Gets whether at least one valid bottom contact exists.</summary>
    public bool IsGrounded
    {
        get
        {
            if (!isActiveAndEnabled) return false;
            foreach (var p in supports) if (Current(p.Key, p.Value)) return true;
            return false;
        }
    }

    /// <summary>Gets the most upward-facing normal among the registered contacts.</summary>
    public Vector3 GroundNormal
    {
        get
        {
            Vector3 best = Vector3.up;
            float highest = -1f;
            foreach (var p in supports)
                if (Current(p.Key, p.Value) && p.Value.normal.y > highest)
                { best = p.Value.normal; highest = p.Value.normal.y; }
            return best;
        }
    }
    /// <summary>Updates the support registry as collisions enter or persist.</summary>
    void OnCollisionEnter(Collision collision) { Track(collision); }
    void OnCollisionStay(Collision collision) { Track(collision); }
    /// <summary>Filters out wall contacts and surfaces steeper than the permitted slope.</summary>
    void Track(Collision collision)
    {
        if (!isActiveAndEnabled) return;
        Collider other = collision.collider;
        if (!Allowed(other)) { supports.Remove(other); return; }
        // The cosine of the maximum slope is the minimum normal.y required for support.
        float minimumY = MinimumFloorNormalY;
        Vector3 best = Vector3.zero;
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            Vector3 normal = contact.normal;
            // A supporting contact must be below the body's centre, not on its back.
            if (normal.y >= minimumY && normal.y > best.y && body &&
                contact.point.y <= body.worldCenterOfMass.y) best = normal;
        }
        if (best.sqrMagnitude > 0f)
            supports[other] = new Support { normal = best, time = Time.fixedTime,
                bodyPosition = body.position, surfacePosition = other.transform.position };
        else supports.Remove(other);
    }
    /// <summary>Removes a support when the collision ends.</summary>
    void OnCollisionExit(Collision collision) { supports.Remove(collision.collider); }
    /// <summary>Clears tracked support contacts before an episode reset.</summary>
    public void ResetContacts() { supports.Clear(); }
    /// <summary>Clears contacts when disabled.</summary>
    void OnDisable() { ResetContacts(); }
}
