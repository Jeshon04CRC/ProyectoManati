using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>Owns VR goals and captures; learned policies continue to own swimming.</summary>
[DefaultExecutionOrder(-250)]
public sealed class ManateeTargetInteraction : MonoBehaviour
{
    public enum TargetState { Idle, Held, Released }
    public SmoothWanderingTarget wanderingTarget;
    public XRGrabInteractable throwableTarget;
    public Transform userReference;
    public Transform[] manateeRoots;
    [Min(0.1f)] public float forwardDistance = 0.8f;
    public float heightOffset = -0.15f;
    [Tooltip("Recover a missed throw after this time; zero disables recovery.")]
    [Min(0f)] public float missedThrowSeconds = 30f;
    public TargetState State { get; private set; }

    readonly List<IManateeEvaluationAgent> agents = new List<IManateeEvaluationAgent>();
    readonly List<Collider> animalColliders = new List<Collider>();
    Rigidbody targetBody;
    Collider[] targetColliders;
    Vector3 previousTargetPosition;
    float releasedAt;
    bool ready, started;

    void Awake()
    {
        if (!wanderingTarget || !throwableTarget || !userReference || manateeRoots == null)
        { Debug.LogError("ManateeTargetInteraction: assign both targets, user reference and manatee roots.", this); enabled = false; return; }
        targetBody = throwableTarget.GetComponent<Rigidbody>();
        var headCamera = userReference.GetComponentInChildren<Camera>();
        if (headCamera) userReference = headCamera.transform;
        targetColliders = throwableTarget.GetComponentsInChildren<Collider>();
        if (!targetBody || targetColliders.Length == 0)
        { Debug.LogError("ManateeTargetInteraction: throwable needs a Rigidbody and collider.", this); enabled = false; return; }
        foreach (var root in manateeRoots)
        {
            if (!root) continue;
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour is IManateeEvaluationAgent agent && !agents.Contains(agent)) agents.Add(agent);
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                if (!animalColliders.Contains(collider)) animalColliders.Add(collider);
        }
        if (agents.Count == 0 || animalColliders.Count == 0)
        { Debug.LogError("ManateeTargetInteraction: no agents/colliders under manatee roots.", this); enabled = false; return; }
        // Configure before Agent.OnEnable: no training reset may teleport the shared goals.
        SetGoal(wanderingTarget.transform);
        var relay = throwableTarget.gameObject.AddComponent<ManateeTargetContact>();
        relay.Owner = this;
        ready = true;
    }

    void OnEnable()
    {
        if (!ready) return;
        throwableTarget.selectEntered.AddListener(OnGrabbed);
        throwableTarget.selectExited.AddListener(OnReleased);
        if (started)
        {
            if (throwableTarget.isSelected) OnGrabbed(null);
            else ReturnToUser();
        }
    }

    void Start()
    {
        started = true;
        ReturnToUser();
    }

    void SetGoal(Transform goal)
    {
        foreach (var agent in agents)
        {
            agent.ConfigureEvaluation(goal);
            agent.SetEvaluationRunning(true);
        }
        previousTargetPosition = goal.position;
    }

    void OnGrabbed(SelectEnterEventArgs args)
    {
        State = TargetState.Held;
        SetGoal(throwableTarget.transform);
    }

    void OnReleased(SelectExitEventArgs args)
    {
        if (throwableTarget.isSelected) return;
        State = TargetState.Released;
        releasedAt = Time.time;
        // XR applies its measured throw velocity after selectExited. Leave physics to XR.
    }

    /// <summary>Accepts contact only while the released target is available and the collider belongs to a configured manatee.</summary>
    public void TryCapture(Collider other)
    {
        if (!ready || !isActiveAndEnabled || State != TargetState.Released || throwableTarget.isSelected) return;
        if (other && other.enabled && other.gameObject.activeInHierarchy && animalColliders.Contains(other)) ReturnToUser();
    }

    void FixedUpdate()
    {
        if (!ready) return;
        if (State == TargetState.Released)
        {
            // Also detects overlaps already present at release, without requiring a new enter event.
            foreach (var animal in animalColliders)
            {
                if (!animal || !animal.enabled || !animal.gameObject.activeInHierarchy) continue;
                foreach (var targetCollider in targetColliders)
                    if (targetCollider && targetCollider.enabled && Physics.ComputePenetration(
                        targetCollider, targetCollider.transform.position, targetCollider.transform.rotation,
                        animal, animal.transform.position, animal.transform.rotation, out _, out _))
                    { TryCapture(animal); break; }
                if (State == TargetState.Idle) break;
            }
            if (State == TargetState.Released && missedThrowSeconds > 0 && Time.time - releasedAt >= missedThrowSeconds)
                ReturnToUser();
        }
        Transform goal = State == TargetState.Idle ? wanderingTarget.transform : throwableTarget.transform;
        Vector3 velocity = State == TargetState.Idle ? wanderingTarget.Velocity :
            (goal.position - previousTargetPosition) / Time.fixedDeltaTime;
        foreach (var agent in agents) agent.SetExternalTargetVelocity(velocity);
        previousTargetPosition = goal.position;
        // Keep a waiting ball floating without making it kinematic: XR must cache dynamic throw physics.
        if (State == TargetState.Idle)
        {
            targetBody.linearVelocity = Vector3.zero;
            targetBody.angularVelocity = Vector3.zero;
            targetBody.Sleep();
        }
    }

    void ReturnToUser()
    {
        if (!ready || throwableTarget.isSelected) return;
        State = TargetState.Idle; // Disarm before teleport, so two animals cannot capture twice.
        SetGoal(wanderingTarget.transform);
        Vector3 forward = Vector3.ProjectOnPlane(userReference.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        Vector3 position = userReference.position + forward * forwardDistance + Vector3.up * heightOffset;
        targetBody.isKinematic = false;
        targetBody.useGravity = false;
        targetBody.linearVelocity = Vector3.zero;
        targetBody.angularVelocity = Vector3.zero;
        targetBody.position = position;
        throwableTarget.transform.position = position;
        targetBody.Sleep();
        Physics.SyncTransforms();
    }

    void OnDisable()
    {
        if (!ready) return;
        throwableTarget.selectEntered.RemoveListener(OnGrabbed);
        throwableTarget.selectExited.RemoveListener(OnReleased);
        foreach (var agent in agents) agent.SetEvaluationRunning(false);
    }
}
