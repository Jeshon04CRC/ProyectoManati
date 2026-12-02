using System.Collections.Generic;
using UnityEngine;

/// <summary>Moves a target after an authorized arrival, without controlling the animal.</summary>
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public sealed class TargetRespawnInFront : MonoBehaviour
{
    [Header("References")]
    [Tooltip("If empty, uses the unique locomotion agent assigned to this target.")]
    public Transform referenceObject;
    [Tooltip("Defaults to this object's Transform. Keep the target outside the animal hierarchy.")]
    public Transform target;
    [Header("Placement")]
    [Min(0f)] public float forwardDistance = 3f;
    public float heightOffset;
    [Header("Allowed activators")]
    [Tooltip("Only colliders under these roots may activate the target. Assign each animal's PhysicsRoot or root object.")]
    public Transform[] allowedActivators = new Transform[0];
    public LayerMask activatorLayers = ~0;

    struct Activator
    {
        public Collider collider;
        public MLocomotionAgent agent;
    }

    readonly List<Activator> activators = new List<Activator>();
    readonly HashSet<MLocomotionAgent> agents = new HashSet<MLocomotionAgent>();
    Collider[] targetColliders;
    Rigidbody targetBody;
    bool ready, contactLatched;

    void OnEnable()
    {
        AutoFillReferences();
        if (!referenceObject || allowedActivators == null || allowedActivators.Length == 0)
        {
            Debug.LogError("TargetRespawnInFront: cannot resolve a unique owner. Assign this Target to the animal's MLocomotionAgent Training Target, or fill Reference Object and Allowed Activators manually.", this);
            return;
        }
        if (target == referenceObject || referenceObject.IsChildOf(target))
        {
            Debug.LogError("TargetRespawnInFront: reference must be independent of the target.", this);
            return;
        }
        targetColliders = target.GetComponentsInChildren<Collider>();
        targetBody = target.GetComponent<Rigidbody>();
        if (targetColliders.Length == 0 || (targetBody && !targetBody.isKinematic))
        {
            Debug.LogError("TargetRespawnInFront: target needs colliders and, if present, a kinematic Rigidbody.", this);
            return;
        }
        foreach (var root in allowedActivators)
        {
            if (!root) continue;
            if (target.IsChildOf(root))
            {
                Debug.LogError("TargetRespawnInFront: target must be outside every activator hierarchy.", this);
                Unsubscribe();
                return;
            }
            foreach (var collider in root.GetComponentsInChildren<Collider>())
            {
                if (activators.Exists(item => item.collider == collider)) continue;
                var body = collider.attachedRigidbody;
                var agent = body ? body.GetComponent<MLocomotionAgent>() : null;
                if (!agent) agent = collider.GetComponentInParent<MLocomotionAgent>();
                activators.Add(new Activator { collider = collider, agent = agent });
                if (agent && agents.Add(agent)) agent.TargetReached += OnTargetReached;
            }
        }
        ready = activators.Count > 0;
        contactLatched = false;
        if (!ready) Debug.LogError("TargetRespawnInFront: no colliders found under Allowed Activators.", this);
        foreach (var agent in agents)
            if (agent.ExternalEvaluation)
                Debug.LogWarning("TargetRespawnInFront: comparison-managed agents are ignored; the comparison owns their targets.", this);
    }

    [ContextMenu("Auto Fill References")]
    public void AutoFillReferences()
    {
        if (!target) target = transform;
        bool hasActivator = false;
        Transform onlyRoot = null;
        int rootCount = 0;
        if (allowedActivators != null)
            foreach (var root in allowedActivators)
                if (root) { hasActivator = true; onlyRoot = root; rootCount++; }
        if (referenceObject && hasActivator) return;

        MLocomotionAgent owner = null;
        bool ambiguous = false;
        foreach (var agent in FindObjectsByType<MLocomotionAgent>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (agent.trainingTarget != target) continue;
            if (hasActivator)
            {
                bool matches = false;
                foreach (var root in allowedActivators)
                    if (root && agent.transform.IsChildOf(root)) { matches = true; break; }
                if (!matches) continue;
            }
            if (owner) { ambiguous = true; break; }
            owner = agent;
        }
        if (owner && !ambiguous)
        {
            if (!referenceObject) referenceObject = owner.transform;
            if (!hasActivator) allowedActivators = new[] { owner.transform };
        }
        // Standalone use without ML-Agents: a single explicitly allowed root is
        // also an unambiguous reference object.
        else if (!referenceObject && rootCount == 1) referenceObject = onlyRoot;
    }

    bool Allowed(Collider collider) => collider && collider.enabled &&
        collider.gameObject.activeInHierarchy &&
        (activatorLayers.value & (1 << collider.gameObject.layer)) != 0;

    void OnTargetReached(MLocomotionAgent agent, Transform reachedTarget)
    {
        if (!ready || !isActiveAndEnabled || reachedTarget != target || agent.ExternalEvaluation) return;
        foreach (var activator in activators)
        {
            if (activator.agent != agent || !Allowed(activator.collider)) continue;
            Reposition();
            return;
        }
    }

    void FixedUpdate()
    {
        if (!ready || !target || !referenceObject) return;
        bool touching = false;
        foreach (var activator in activators)
        {
            if (!Allowed(activator.collider)) continue;
            // Active locomotion agents report arrival after reward accounting. Never
            // race their FixedUpdate or the comparison manager by polling them here.
            if (activator.agent && (activator.agent.isActiveAndEnabled || activator.agent.ExternalEvaluation)) continue;
            foreach (var targetCollider in targetColliders)
            {
                if (!targetCollider || !targetCollider.enabled || !targetCollider.gameObject.activeInHierarchy) continue;
                if (Physics.ComputePenetration(targetCollider, targetCollider.transform.position,
                    targetCollider.transform.rotation, activator.collider, activator.collider.transform.position,
                    activator.collider.transform.rotation, out _, out _))
                {
                    touching = true;
                    break;
                }
            }
            if (touching) break;
        }
        if (touching && !contactLatched)
        {
            contactLatched = true;
            Reposition();
        }
        else if (!touching) contactLatched = false;
    }

    void Reposition()
    {
        if (!target || !referenceObject) return;
        Vector3 newPosition = referenceObject.position +
            referenceObject.forward * forwardDistance + Vector3.up * heightOffset;
        if (targetBody) targetBody.position = newPosition;
        target.position = newPosition;
        Physics.SyncTransforms();
    }

    void OnDisable()
    {
        Unsubscribe();
        ready = false;
        contactLatched = false;
    }

    void Unsubscribe()
    {
        foreach (var agent in agents)
            if (agent) agent.TargetReached -= OnTargetReached;
        agents.Clear();
        activators.Clear();
    }
}
