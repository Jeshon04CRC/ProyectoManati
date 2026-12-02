using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// A lettuce in the VR experiment: sits in the basket, can be grabbed and released or thrown, floats in the
/// water, is taken by the manatee's flippers, and is restocked in the basket after it is eaten.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(XRGrabInteractable), typeof(MVisualInterest))]
public sealed class MVRLettuce : MonoBehaviour
{
    /// <summary>Life cycle of the lettuce.</summary>
    internal enum State { InBasket, Held, Released, InFlippers, Spent }

    /// <summary>Height in metres the lettuce rises to after release.</summary>
    [SerializeField, Min(0f)] float floatRise = 0.2f;
    /// <summary>A released lettuce that is not eaten returns to the basket after this time.</summary>
    [SerializeField, Min(1f)] float returnAfterSeconds = 95f;
    /// <summary>Seconds after being eaten before a new lettuce appears in the basket.</summary>
    [SerializeField, Min(0f)] float restockSeconds = 18f;

    XRGrabInteractable grab;
    Rigidbody body;
    MVisualInterest interest;
    Transform surface;
    Vector3 slot, servingScale;
    Quaternion slotRotation;
    float neutralHeight, restockAt;

    /// <summary>Current state.</summary>
    internal State Current { get; private set; }
    /// <summary>Time of the last state change.</summary>
    internal float ChangedAt { get; private set; }
    /// <summary>World velocity (followed by the manatee).</summary>
    internal Vector3 Velocity => body ? body.linearVelocity : Vector3.zero;
    /// <summary>Visual interest the manatee looks at.</summary>
    internal MVisualInterest Interest => interest;
    /// <summary>True when released in the water and not held.</summary>
    internal bool IsAvailableToEat => Current == State.Released && !grab.isSelected;

    /// <summary>Stores the basket slot and caches components.</summary>
    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        body = GetComponent<Rigidbody>();
        interest = GetComponent<MVisualInterest>();
        slot = transform.localPosition;
        slotRotation = transform.localRotation;
        servingScale = transform.localScale;
        interest.available = false;
        body.useGravity = false;
        body.Sleep();
    }

    /// <summary>Subscribes to the grab events.</summary>
    void OnEnable()
    {
        grab.selectEntered.AddListener(OnGrab);
        grab.selectExited.AddListener(OnDrop);
    }

    /// <summary>Unsubscribes from the grab events.</summary>
    void OnDisable()
    {
        grab.selectEntered.RemoveListener(OnGrab);
        grab.selectExited.RemoveListener(OnDrop);
    }

    /// <summary>Sets the water surface and ignores collisions with the manatee.</summary>
    internal void ConfigureWater(Transform waterLevel, Collider animal)
    {
        surface = waterLevel;
        foreach (var shape in GetComponentsInChildren<Collider>())
            if (animal && !shape.isTrigger) Physics.IgnoreCollision(animal, shape);
    }

    /// <summary>Marks the lettuce as held.</summary>
    void OnGrab(SelectEnterEventArgs _)
    {
        Current = State.Held;
        ChangedAt = Time.time;
        interest.available = true;
    }

    /// <summary>Marks the lettuce as released.</summary>
    void OnDrop(SelectExitEventArgs _)
    {
        if (grab.isSelected || Current != State.Held) return;
        ResumeFloating();
    }

    /// <summary>Releases the lettuce back into the water.</summary>
    internal void ResumeFloating()
    {
        if (Current == State.Spent) return;
        Current = State.Released;
        ChangedAt = Time.time;
        neutralHeight = body.position.y + floatRise;
        if (surface) neutralHeight = Mathf.Min(neutralHeight, surface.position.y - 0.3f);
        body.isKinematic = false;
        body.detectCollisions = true;
        grab.enabled = true;
        interest.available = true;
    }

    /// <summary>Freezes the physics while the manatee carries it.</summary>
    internal void TakeInFlippers()
    {
        if (!IsAvailableToEat) return;
        Current = State.InFlippers;
        interest.available = false;
        grab.enabled = false;
        body.linearVelocity = body.angularVelocity = Vector3.zero;
        body.isKinematic = true;
        body.detectCollisions = false;
    }

    /// <summary>Hides the eaten lettuce and schedules the restock.</summary>
    internal void MarkSpent(float now)
    {
        Current = State.Spent;
        restockAt = now + restockSeconds;
    }

    /// <summary>Restocks or returns the lettuce when due.</summary>
    internal void Refresh(float now)
    {
        if ((Current == State.Spent && now >= restockAt) ||
            (Current == State.Released && now - ChangedAt > returnAfterSeconds))
            ReturnToBasket();
    }

    /// <summary>Puts the lettuce back in its basket slot.</summary>
    void ReturnToBasket()
    {
        Current = State.InBasket;
        interest.available = false;
        transform.SetLocalPositionAndRotation(slot, slotRotation);
        transform.localScale = servingScale;
        body.detectCollisions = true;
        body.isKinematic = false;
        body.position = transform.position;
        body.rotation = transform.rotation;
        body.linearVelocity = body.angularVelocity = Vector3.zero;
        grab.enabled = true;
        gameObject.SetActive(true);
        body.Sleep();
    }

    /// <summary>Buoyancy and drag while floating.</summary>
    void FixedUpdate()
    {
        if (Current != State.Released || grab.isSelected || body.isKinematic) return;
        // XR provides the throw velocity. The water damps the motion and levels the lettuce.
        body.AddForce(Vector3.up * Mathf.Clamp((neutralHeight - body.position.y) * 0.65f, -0.55f, 0.22f),
            ForceMode.Acceleration);
    }
}
