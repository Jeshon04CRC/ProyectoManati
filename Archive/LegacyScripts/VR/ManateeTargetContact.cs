using UnityEngine;

/// <summary>Forwards only physical contacts; the controller validates the animal and interaction state.</summary>
public sealed class ManateeTargetContact : MonoBehaviour
{
    public ManateeTargetInteraction Owner { get; set; }
    void OnCollisionEnter(Collision collision) => ForwardContact(collision.collider);
    void OnCollisionStay(Collision collision) => ForwardContact(collision.collider);
    void OnTriggerEnter(Collider other) => ForwardContact(other);
    void OnTriggerStay(Collider other) => ForwardContact(other);

    void ForwardContact(Collider other)
    {
        if (Owner) Owner.TryCapture(other);
    }
}
