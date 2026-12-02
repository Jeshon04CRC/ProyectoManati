using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Grass-seed bag in the VR experiment. While held, activating it or tipping the opening downwards pours seeds
/// onto the plot below (<see cref="MVRSeedPlot.TrySow"/>). It returns to its stand after release.
/// </summary>
[RequireComponent(typeof(XRGrabInteractable), typeof(Rigidbody))]
public sealed class MVRSeedBag : MonoBehaviour
{
    /// <summary>Plots that can be sown.</summary>
    [SerializeField] MVRSeedPlot[] plots;
    /// <summary>Bag opening; its up axis must point down to pour.</summary>
    [SerializeField] Transform opening;
    /// <summary>How much the opening must point down (0..1) to pour.</summary>
    [SerializeField, Range(0f, 1f)] float invertedThreshold = 0.32f;
    XRGrabInteractable grab;
    Rigidbody body;
    Vector3 storage;
    Quaternion storageRotation;
    bool returnToStorage;

    /// <summary>Stores the storage pose.</summary>
    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        body = GetComponent<Rigidbody>();
        storage = transform.localPosition;
        storageRotation = transform.localRotation;
    }

    /// <summary>Subscribes to grab events.</summary>
    void OnEnable()
    {
        grab.activated.AddListener(OnActivate);
        grab.selectExited.AddListener(OnDrop);
    }

    /// <summary>Unsubscribes from grab events.</summary>
    void OnDisable()
    {
        grab.activated.RemoveListener(OnActivate);
        grab.selectExited.RemoveListener(OnDrop);
    }

    /// <summary>Pours when the trigger is pressed.</summary>
    void OnActivate(ActivateEventArgs _) => Pour();
    /// <summary>Schedules the return to storage.</summary>
    void OnDrop(SelectExitEventArgs _) => returnToStorage = true;

    /// <summary>Sows the first plot below the opening.</summary>
    void Pour()
    {
        if (!grab.isSelected || !opening) return;
        foreach (var plot in plots)
            if (plot.TrySow(opening.position)) return;
    }

    /// <summary>Pours automatically while the bag is tipped.</summary>
    void Update()
    {
        if (grab.isSelected && opening && Vector3.Dot(opening.up, Vector3.down) > invertedThreshold)
            Pour();
    }

    /// <summary>Returns the bag to its stand after release.</summary>
    void LateUpdate()
    {
        if (!returnToStorage || grab.isSelected) return;
        returnToStorage = false;
        transform.SetLocalPositionAndRotation(storage, storageRotation);
        body.position = transform.position;
        body.rotation = transform.rotation;
    }
}
