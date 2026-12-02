using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Marks an object the manatee can see (food, a sprout, a breathing marker, a training stimulus).
/// </summary>
/// <remarks>
/// Enabled instances register themselves in <see cref="Active"/>. <see cref="MVisualAttentionSensor"/> checks
/// each one for range, field of view and occlusion using <see cref="visibilityCollider"/>.
/// </remarks>
[DisallowMultipleComponent]
public sealed class MVisualInterest : MonoBehaviour
{
    /// <summary>Point the eyes aim at. When empty, the centre of <see cref="visibilityCollider"/> is used.</summary>
    public Transform visualPoint;
    /// <summary>Collider that sight rays must hit. Its layer must be in the sensor's interest layers.</summary>
    public Collider visibilityCollider;
    /// <summary>Semantic importance. Observed (squashed) by the policy and used by the training evaluator.</summary>
    public int priority = 1;
    /// <summary>When false the point is ignored by the sensor (for example, food that is already being eaten).</summary>
    public bool available = true;
    /// <summary>World position the eyes should look at.</summary>
    public Vector3 Position => visualPoint ? visualPoint.position : visibilityCollider.bounds.center;

    /// <summary>Every enabled interest point in all loaded scenes.</summary>
    static readonly List<MVisualInterest> active = new List<MVisualInterest>();
    /// <summary>Every enabled interest point in all loaded scenes.</summary>
    public static IReadOnlyList<MVisualInterest> Active => active;

    /// <summary>Creates a tinted trigger sphere that acts as a visible marker in the reference object's scene and layer.</summary>
    /// <param name="reference">Object whose scene, layer and material are copied.</param>
    /// <param name="markerName">Name of the new GameObject.</param>
    /// <param name="radius">Sphere radius in metres.</param>
    /// <param name="color">Tint applied through a property block.</param>
    /// <returns>The interest component on the new marker.</returns>
    internal static MVisualInterest CreateMarker(Transform reference, string markerName, float radius, Color color)
    {
        var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = markerName;
        SceneManager.MoveGameObjectToScene(marker, reference.gameObject.scene);
        marker.layer = reference.gameObject.layer;
        marker.transform.localScale = Vector3.one * (2f * radius);
        var sphere = marker.GetComponent<SphereCollider>();
        sphere.isTrigger = true;
        var interest = marker.AddComponent<MVisualInterest>();
        interest.visibilityCollider = sphere;
        interest.visualPoint = marker.transform;
        var renderer = marker.GetComponent<Renderer>();
        var referenceRenderer = reference.GetComponentInChildren<Renderer>(true);
        if (referenceRenderer) renderer.sharedMaterial = referenceRenderer.sharedMaterial;
        var tint = new MaterialPropertyBlock();
        tint.SetColor("_BaseColor", color);
        tint.SetColor("_Color", color);
        renderer.SetPropertyBlock(tint);
        return interest;
    }

    /// <summary>Uses this object's own collider by default.</summary>
    void Reset() => visibilityCollider = GetComponent<Collider>();
    /// <summary>Registers the point in <see cref="Active"/>.</summary>
    void OnEnable()
    {
        if (!visibilityCollider) visibilityCollider = GetComponent<Collider>();
        active.Add(this);
    }
    /// <summary>Removes the point from <see cref="Active"/>.</summary>
    void OnDisable() => active.Remove(this);
}
