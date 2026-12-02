using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

/// <summary>
/// Adds scene-specific physics layers to the near/far grab casters of both XR hands at startup, without
/// editing the shared XR Interaction Toolkit sample prefabs.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-200)]
public sealed class XRGrabPhysicsLayers : MonoBehaviour
{
    /// <summary>XR Origin whose interactors are updated.</summary>
    public Transform xrOrigin;
    /// <summary>Unity physics layers (not XR interaction layers) added to the existing caster masks.</summary>
    [Tooltip("Unity physics layers, not XR Interaction Layers. Existing caster masks are preserved.")]
    public LayerMask additionalGrabLayers;

    /// <summary>Adds the layers to every caster under <see cref="xrOrigin"/>.</summary>
    void OnEnable()
    {
        if (!xrOrigin)
        {
            Debug.LogError("XRGrabPhysicsLayers: assign the XR Origin.", this);
            return;
        }
        foreach (var interactor in xrOrigin.GetComponentsInChildren<NearFarInteractor>(true))
        {
            if (interactor.nearInteractionCaster is SphereInteractionCaster near)
                near.physicsLayerMask |= additionalGrabLayers.value;
            if (interactor.farInteractionCaster is CurveInteractionCaster far)
                far.raycastMask |= additionalGrabLayers.value;
        }
    }
}
