using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Edible grass area. Its box collider is a trigger so the manatee can walk through it; grazing checks whether
/// a floor point lies inside any enabled patch of the same scene.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class MGrassPatch : MonoBehaviour
{
    /// <summary>All enabled patches.</summary>
    static readonly HashSet<MGrassPatch> patches = new HashSet<MGrassPatch>();
    BoxCollider area;

    /// <summary>Registers the patch.</summary>
    void OnEnable()
    {
        area = GetComponent<BoxCollider>();
        patches.Add(this);
    }

    /// <summary>Unregisters the patch.</summary>
    void OnDisable() => patches.Remove(this);
    /// <summary>Makes the collider a trigger when the component is added.</summary>
    void Reset() => GetComponent<BoxCollider>().isTrigger = true;

    /// <summary>True when <paramref name="floorPoint"/> lies inside an enabled patch of <paramref name="scene"/>.</summary>
    internal static bool Contains(Scene scene, Vector3 floorPoint)
    {
        foreach (var patch in patches)
        {
            if (patch.gameObject.scene != scene || !patch.area.enabled) continue;
            Vector3 offset = patch.transform.InverseTransformPoint(floorPoint) - patch.area.center;
            Vector3 half = patch.area.size * 0.5f;
            if (Mathf.Abs(offset.x) <= half.x && Mathf.Abs(offset.z) <= half.z &&
                Mathf.Abs(offset.y) <= half.y)
                return true;
        }
        return false;
    }
}
