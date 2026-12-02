using UnityEngine;

/// <summary>Trains or runs the base locomotion policy, with optional direct-path target validation.</summary>
[RequireComponent(typeof(MSwimMotor), typeof(MLocomotionMetrics))]
public class MLocomotionAgent : ManateeLocomotionAgentBase
{
    [Tooltip("Reject targets with a blocked direct corridor. No obstacle-avoidance policy is assumed.")]
    public bool requireClearSpawnPath = true;

    // Raised after capture reward/metrics are recorded. Subscribers may move the target.
    public event System.Action<MLocomotionAgent, Transform> TargetReached;

    void OnCollisionEnter(Collision other)
    {
        RegisterTargetContact(other.collider);
        if (episodeActive && SpawnObstacle(other.collider)) obstacleContacts++;
    }

    protected override bool HasSpawnRoute(Vector3 reference, Vector3 approach, float radius) =>
        !requireClearSpawnPath || ClearSpawnPath(reference, approach, radius);

    protected override void RaiseTargetReached(Transform target) =>
        TargetReached?.Invoke(this, target);
}
