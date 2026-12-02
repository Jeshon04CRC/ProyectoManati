using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;
using Unity.MLAgents;
using Unity.MLAgents.Policies;

/// <summary>Paired evaluation using the original agent policies and one physics clock.</summary>
[DefaultExecutionOrder(-20000)]
[DisallowMultipleComponent]
public sealed class ManateeComparisonManager : MonoBehaviour
{
    [Header("AGENTS")]
    [FormerlySerializedAs("ppoAgent")]
    [SerializeField] Agent agentA;
    [FormerlySerializedAs("heuristicAgent")]
    [SerializeField] Agent agentB;
    [Header("TARGETS")]
    [FormerlySerializedAs("ppoTarget")]
    [SerializeField] Transform targetA;
    [FormerlySerializedAs("heuristicTarget")]
    [SerializeField] Transform targetB;
    [Header("ARENA")]
    [SerializeField] BoxCollider trainingTargetSpawnBox;
    [Tooltip("Local X is the mirror normal; local Y must point up. Defaults to the spawn box center/orientation.")]
    [SerializeField] Transform mirrorCenter;
    [Header("TARGET SPAWNING")]
    [SerializeField, Min(0.1f)] float minimumTargetDistance = 3f;
    [SerializeField, Min(0.1f)] float maximumTargetDistance = 30f;
    [Tooltip("World metres relative to each animal's starting height.")]
    [SerializeField] float minimumTargetHeight = -3f;
    [SerializeField] float maximumTargetHeight = 3f;
    [SerializeField, Min(1)] int maximumSpawnAttempts = 1024;
    [SerializeField, Min(0.0001f)] float mirrorDistanceTolerance = 0.01f;
    [SerializeField] LayerMask obstacleLayers = ~0;
    [SerializeField, Min(0f)] float spawnClearance = 0.05f;
    [Header("COMPARISON")]
    [SerializeField] bool automaticStart = true;
    [SerializeField] bool unlimitedRounds = true;
    [SerializeField, Min(1)] int maximumRounds = 20;
    [SerializeField, Min(0f)] float drawTimeTolerance = 0.02f;
    [SerializeField, Min(0f)] float resultDisplayDuration = 3f;
    [Header("UI")]
    [SerializeField] bool showStatistics = true;
    [SerializeField] Vector2 panelPosition = new Vector2(16, 16);
    [SerializeField, Range(0.5f, 2f)] float panelScale = 1f;
    [SerializeField] bool showLiveTimer = true;
    [Header("DEBUG")]
    [SerializeField] bool showGizmos = true;
    [SerializeField] bool logRoundResults = true;
    [SerializeField] bool logSpawnPositions = true;

    public enum ComparisonState { Preparing, Running, WaitingForSecond, Results, Resetting, Stopped }
    public ComparisonState State { get; private set; } = ComparisonState.Preparing;
    public float ModelAInitialDistance { get; private set; }
    public float ModelBInitialDistance { get; private set; }
    public float InitialDistanceDifference => Mathf.Abs(ModelAInitialDistance - ModelBInitialDistance);

    sealed class Racer
    {
        public MSwimMotor motor;
        public Agent agent;
        public Rigidbody body;
        public Transform target;
        public Collider[] colliders, targetColliders;
        public Vector3 start;
        public Quaternion rotation;
        public bool finished;
        public float arrival;
    }

    struct CollisionPair
    {
        public Collider a, b;
        public bool ignored;
    }

    Racer aRacer, bRacer;
    readonly List<CollisionPair> ignoredPairs = new List<CollisionPair>();
    readonly Collider[] overlaps = new Collider[128];
    readonly RaycastHit[] casts = new RaycastHit[128];
    Vector3 planePoint, planeNormal;
    float clock, resultsClock, sumA, sumB;
    float bestA = float.PositiveInfinity, bestB = float.PositiveInfinity;
    int round, completed, winsA, winsB, draws;
    bool initialized, startRequested;
    Quaternion initialTargetARotation, mirroredTargetRotation;
    string message = "Ready", winner = "";
    GUIStyle textStyle, titleStyle;
    static readonly Color ModelAColor = new Color(0.35f, 0.7f, 1f);
    static readonly Color ModelBColor = new Color(1f, 0.65f, 0.25f);

    // Resolves the user's unsaved hierarchy without editing the scene on disk.
    [ContextMenu("Find comparison references")]
    void FindReferences()
    {
        if (!agentA) agentA = FindAgent("AgentA") ?? FindAgent("ManateePPO");
        if (!agentB) agentB = FindAgent("AgentB") ?? FindAgent("ManateeHO");
        if (!targetA) targetA = FindTransform("TargetA") ?? FindTransform("TargetPPO");
        if (!targetB) targetB = FindTransform("TargetB") ?? FindTransform("TargetHO");
        if (!trainingTargetSpawnBox)
        {
            var box = FindTransform("TrainingTargetSpawnBox");
            if (box) trainingTargetSpawnBox = box.GetComponent<BoxCollider>();
        }
    }

    static Transform FindTransform(string name)
    {
        var obj = GameObject.Find(name);
        return obj ? obj.transform : null;
    }

    static Agent FindAgent(string name)
    {
        var root = FindTransform(name);
        if (!root) return null;
        foreach (var candidate in root.GetComponentsInChildren<Agent>(true))
            if (candidate is IManateeEvaluationAgent) return candidate;
        return null;
    }

    void Awake()
    {
        try
        {
            FindReferences();
            ValidateReferences();
            planePoint = mirrorCenter ? mirrorCenter.position :
                trainingTargetSpawnBox.transform.TransformPoint(trainingTargetSpawnBox.center);
            var frame = mirrorCenter ? mirrorCenter : trainingTargetSpawnBox.transform;
            planeNormal = frame.right.normalized;
            Require(Vector3.Dot(frame.up, Vector3.up) > 0.999f,
                "Mirror frame must be upright (yaw rotation is supported).");
            Require(maximumTargetDistance >= minimumTargetDistance && minimumTargetDistance > 0f &&
                maximumTargetHeight >= minimumTargetHeight && maximumSpawnAttempts > 0 &&
                mirrorDistanceTolerance > 0f && maximumRounds > 0,
                "Invalid spawn or round limits.");

            aRacer = PrepareAgent(agentA, targetA);
            bRacer = PrepareAgent(agentB, targetB);
            Require(Mathf.Abs(Vector3.Dot(aRacer.start - planePoint, planeNormal)) > 0.5f,
                "Model A start must be on one side of the mirror plane, not at its center.");
            // ResetRacer applies this mirrored pose only when a round begins.
            bRacer.start = MirrorPoint(aRacer.start);
            bRacer.rotation = Quaternion.LookRotation(MirrorVector(aRacer.rotation * Vector3.forward),
                MirrorVector(aRacer.rotation * Vector3.up));
            Require(!StartingBodiesOverlap(out string overlap), "Starting bodies intersect: " + overlap);
            initialTargetARotation = targetA.rotation;
            mirroredTargetRotation = Quaternion.LookRotation(
                MirrorVector(initialTargetARotation * Vector3.forward),
                MirrorVector(initialTargetARotation * Vector3.up));
            ValidateTargetGeometry();
            IgnoreBetween(aRacer.colliders, bRacer.colliders);
            IgnoreBetween(aRacer.colliders, bRacer.targetColliders);
            IgnoreBetween(bRacer.colliders, aRacer.targetColliders);
            ((IManateeEvaluationAgent)agentA).ConfigureEvaluation(targetA);
            ((IManateeEvaluationAgent)agentB).ConfigureEvaluation(targetB);
            EnableStartingPhysics(aRacer);
            EnableStartingPhysics(bRacer);
            // Prepare both evaluation targets before enabling either policy.
            agentA.enabled = true;
            agentB.enabled = true;
            agentA.GetComponent<DecisionRequester>().enabled = true;
            agentB.GetComponent<DecisionRequester>().enabled = true;
            initialized = true;
            startRequested = automaticStart;
            message = automaticStart ? "Preparing" : "Press Start comparison";
        }
        catch (Exception exception) { Fail(exception.Message); }
    }

    void ValidateReferences()
    {
        Require(agentA && agentB && agentA != agentB,
            "Assign two distinct MLocomotionAgent or MObstacleAvoidanceAgent components from the PhysicsRoot objects.");
        Require(targetA && targetB && targetA != targetB,
            "Assign distinct TargetPPO and TargetHO transforms.");
        Require(trainingTargetSpawnBox, "Assign TrainingTargetSpawnBox (BoxCollider).");
        Require(trainingTargetSpawnBox.isTrigger || !trainingTargetSpawnBox.enabled,
            "Spawn box must be a trigger or disabled, not a solid obstacle.");
        Require(!trainingTargetSpawnBox.transform.IsChildOf(agentA.transform) &&
            !trainingTargetSpawnBox.transform.IsChildOf(agentB.transform),
            "Spawn volume must be outside both animals.");
        Require(agentA.gameObject.activeInHierarchy && agentB.gameObject.activeInHierarchy,
            "Both agent objects must be active.");
        Require(!targetA.IsChildOf(agentA.transform) && !targetA.IsChildOf(agentB.transform) &&
            !targetB.IsChildOf(agentA.transform) && !targetB.IsChildOf(agentB.transform),
            "Targets must be outside both physical animals.");
        Require(!trainingTargetSpawnBox.transform.IsChildOf(targetA) &&
            !trainingTargetSpawnBox.transform.IsChildOf(targetB),
            "Spawn volume must not move with a target.");
        Require(agentA is IManateeEvaluationAgent && agentB is IManateeEvaluationAgent,
            "Agent A and B must be MLocomotionAgent or MObstacleAvoidanceAgent.");
        Require(!((IManateeEvaluationAgent)agentA).ExternalEvaluation && !((IManateeEvaluationAgent)agentB).ExternalEvaluation,
            "An agent is already owned by another comparison. Use one manager per pair.");
    }

    Racer PrepareAgent(Agent agent, Transform target)
    {
        var parameters = agent.GetComponent<BehaviorParameters>();
        Require(parameters, "Missing BehaviorParameters on " + agent.name);
        Require(agent.GetComponent<DecisionRequester>(),
            (agent == agentA ? "Model A" : "Model B") + " (" + agent.name +
            "): add a Decision Requester to the same GameObject as the agent.");
        Require(parameters.BrainParameters.ActionSpec.NumContinuousActions == 5 &&
            parameters.BrainParameters.ActionSpec.NumDiscreteActions == 0 &&
            parameters.BrainParameters.VectorObservationSize == ((IManateeEvaluationAgent)agent).ObservationCount,
            "Observation size must match the agent mode (25 legacy / 28 pursuit); five continuous actions are required.");
        var motor = ((IManateeEvaluationAgent)agent).Motor ? ((IManateeEvaluationAgent)agent).Motor : agent.GetComponent<MSwimMotor>();
        Require(motor && motor.Body, "Missing motor/Rigidbody on " + agent.name);
        Require(motor.Body == agent.GetComponent<Rigidbody>(),
            "The agent must be on its physical Rigidbody (PhysicsRoot).");
        var racer = new Racer {
            agent = agent, target = target, motor = motor, body = motor.Body,
            start = motor.Body.position, rotation = motor.Body.rotation,
            colliders = motor.Body.GetComponentsInChildren<Collider>(),
            targetColliders = target.GetComponentsInChildren<Collider>()
        };
        Require(motor.gameObject.activeInHierarchy,
            (agent == agentA ? "Model A" : "Model B") + ": activate the GameObject containing the swim motor.");
        Require(racer.colliders.Length > 0 && racer.targetColliders.Length > 0,
            "Both animals and targets need real, enabled colliders.");
        bool usableBody = false;
        foreach (var collider in racer.colliders)
            if (collider.enabled && !collider.isTrigger && collider.attachedRigidbody == racer.body)
            {
                Require(collider is CapsuleCollider || collider is SphereCollider || collider is BoxCollider ||
                    (collider is MeshCollider mesh && mesh.convex), "Body collider must support ComputePenetration.");
                usableBody = true;
            }
        Require(usableBody, "No enabled physical collider attached to " + agent.name);
        foreach (var collider in racer.targetColliders)
        {
            Require(collider.enabled && collider.gameObject.activeInHierarchy && collider.isTrigger,
                "Target colliders must be active triggers.");
            Require(!collider.attachedRigidbody || collider.attachedRigidbody.isKinematic,
                "Targets must be static or use kinematic Rigidbody components.");
        }
        // Manual driver already yields to an active MLocomotionAgent.
        return racer;
    }

    // Called once after both racers pass validation, before the first physics step.
    static void EnableStartingPhysics(Racer racer)
    {
        if (racer.body.isKinematic) racer.body.isKinematic = false;
        if (!racer.motor.enabled) racer.motor.enabled = true;
    }

    static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    /// <summary>Schedules a fresh paired session on the next physics update.</summary>
    public void StartComparison()
    {
        if (initialized && round == 0 && State == ComparisonState.Preparing) startRequested = true;
    }

    void FixedUpdate()
    {
        if (!initialized) return;
        if (State == ComparisonState.Preparing && startRequested)
        {
            startRequested = false;
            BeginRound();
            return;
        }
        if (State == ComparisonState.Results)
        {
            resultsClock += Time.fixedDeltaTime;
            if (resultsClock >= resultDisplayDuration)
            {
                if (!unlimitedRounds && completed >= maximumRounds)
                {
                    State = ComparisonState.Stopped;
                    message = "Session completed";
                }
                else BeginRound();
            }
            return;
        }
        if (State != ComparisonState.Running && State != ComparisonState.WaitingForSecond) return;
        if (!aRacer.agent.isActiveAndEnabled || !bRacer.agent.isActiveAndEnabled)
        {
            Fail("An agent was disabled during evaluation. Restart Play after correcting it.");
            return;
        }
        clock += Time.fixedDeltaTime;
        CheckArrival(aRacer);
        CheckArrival(bRacer);
        if (aRacer.finished && bRacer.finished) CompleteRound();
        else if (aRacer.finished || bRacer.finished) State = ComparisonState.WaitingForSecond;
    }

    void BeginRound()
    {
        State = ComparisonState.Resetting;
        try
        {
            ResetRacer(aRacer);
            ResetRacer(bRacer);
            Physics.SyncTransforms();
            State = ComparisonState.Preparing;
            Require(TrySpawn(out Vector3 p, out Vector3 h),
                "No valid mirrored pair. Check box, mirror plane, distances, heights and obstacles.");
            aRacer.target.SetPositionAndRotation(p, initialTargetARotation);
            bRacer.target.SetPositionAndRotation(h, mirroredTargetRotation);
            Physics.SyncTransforms();
            ModelAInitialDistance = Vector3.Distance(aRacer.body.position, p);
            ModelBInitialDistance = Vector3.Distance(bRacer.body.position, h);
            Require(InitialDistanceDifference <= mirrorDistanceTolerance, "Initial distance equality check failed.");
            round++;
            clock = resultsClock = 0f;
            winner = "";
            ((IManateeEvaluationAgent)aRacer.agent).SetEvaluationRunning(true);
            ((IManateeEvaluationAgent)bRacer.agent).SetEvaluationRunning(true);
            State = ComparisonState.Running;
            message = "Both moving";
            if (logSpawnPositions)
                Debug.Log($"Comparison round {round}: Model A={p:F3}, Model B={h:F3}; distances " +
                    $"{ModelAInitialDistance:F5}/{ModelBInitialDistance:F5} m; delta={InitialDistanceDifference:F6} m", this);
        }
        catch (Exception exception) { Fail(exception.Message); }
    }

    void ResetRacer(Racer racer)
    {
        racer.body.position = racer.start;
        racer.body.rotation = racer.rotation;
        racer.body.linearVelocity = Vector3.zero;
        racer.body.angularVelocity = Vector3.zero;
        racer.finished = false;
        racer.arrival = 0f;
    }

    void CheckArrival(Racer racer)
    {
        if (racer.finished) return;
        bool touching = ((IManateeEvaluationAgent)racer.agent).EvaluationContact;
        foreach (var bodyCollider in racer.colliders)
        {
            if (touching) break;
            if (!bodyCollider || !bodyCollider.enabled || bodyCollider.isTrigger ||
                bodyCollider.attachedRigidbody != racer.body) continue;
            foreach (var targetCollider in racer.targetColliders)
            {
                if (!targetCollider || !targetCollider.enabled) continue;
                if (Physics.ComputePenetration(bodyCollider, bodyCollider.transform.position,
                    bodyCollider.transform.rotation, targetCollider, targetCollider.transform.position,
                    targetCollider.transform.rotation, out _, out _))
                { touching = true; break; }
            }
        }
        if (!touching) return;
        racer.arrival = clock;
        racer.finished = true;
    }

    void CompleteRound()
    {
        // Only Running/WaitingForSecond can reach here, so totals are updated once.
        completed++;
        sumA += aRacer.arrival; sumB += bRacer.arrival;
        bestA = Mathf.Min(bestA, aRacer.arrival);
        bestB = Mathf.Min(bestB, bRacer.arrival);
        float difference = aRacer.arrival - bRacer.arrival;
        if (Mathf.Abs(difference) <= drawTimeTolerance) { draws++; winner = "DRAW"; }
        else if (difference < 0f) { winsA++; winner = "Model A"; }
        else { winsB++; winner = "Model B"; }
        State = ComparisonState.Results;
        resultsClock = 0f;
        message = "Round completed";
        if (logRoundResults)
            Debug.Log($"Round {round}: Model A {aRacer.arrival:F3}s, Model B {bRacer.arrival:F3}s; winner {winner}; " +
                $"difference {Mathf.Abs(difference):F3}s. Score {winsA}/{winsB}, draws {draws}.", this);
    }

    Vector3 MirrorPoint(Vector3 point) => point - 2f * Vector3.Dot(point - planePoint, planeNormal) * planeNormal;
    Vector3 MirrorVector(Vector3 direction) => Vector3.Reflect(direction, planeNormal);

    static float TargetRadius(Racer racer)
    {
        float radius = 0f;
        foreach (var c in racer.targetColliders)
        {
            if (c is SphereCollider sphere)
            {
                Vector3 scale = sphere.transform.lossyScale;
                radius = Mathf.Max(radius, sphere.radius * Mathf.Max(Mathf.Abs(scale.x),
                    Mathf.Abs(scale.y), Mathf.Abs(scale.z)) +
                    Vector3.Distance(sphere.transform.TransformPoint(sphere.center), racer.target.position));
            }
            else radius = Mathf.Max(radius, Vector3.Distance(c.bounds.center, racer.target.position) + c.bounds.extents.magnitude);
        }
        return radius;
    }

    bool StartingBodiesOverlap(out string details)
    {
        // Test the actual collider shapes at the proposed poses. A sphere around an
        // elongated capsule falsely rejects valid side-by-side starting lanes.
        foreach (var a in aRacer.colliders)
        {
            if (!IsPhysicalBodyCollider(a, aRacer)) continue;
            ColliderStartPose(aRacer, a, out Vector3 pa, out Quaternion qa);
            foreach (var b in bRacer.colliders)
            {
                if (!IsPhysicalBodyCollider(b, bRacer)) continue;
                ColliderStartPose(bRacer, b, out Vector3 pb, out Quaternion qb);
                if (Physics.ComputePenetration(a, pa, qa, b, pb, qb,
                    out _, out float depth) && depth > 0.0001f)
                {
                    details = $"{a.name} / {b.name} (penetration {depth:F4} m)";
                    return true;
                }
            }
        }
        details = "";
        return false;
    }

    static bool IsPhysicalBodyCollider(Collider collider, Racer racer) =>
        collider && collider.enabled && collider.gameObject.activeInHierarchy &&
        !collider.isTrigger && collider.attachedRigidbody == racer.body;

    static void ColliderStartPose(Racer racer, Collider collider,
        out Vector3 position, out Quaternion rotation)
    {
        // Preserve child offsets, world scale and local rotations without teleporting
        // either body or changing the current physics scene during validation.
        Quaternion delta = racer.rotation * Quaternion.Inverse(racer.body.rotation);
        position = racer.start + delta * (collider.transform.position - racer.body.position);
        rotation = delta * collider.transform.rotation;
    }

    void ValidateTargetGeometry()
    {
        // These evaluation targets are spheres. Centered equal spheres make capture
        // difficulty invariant under reflection, rotation and different visual materials.
        Require(aRacer.targetColliders.Length == 1 && bRacer.targetColliders.Length == 1 &&
            aRacer.targetColliders[0] is SphereCollider && bRacer.targetColliders[0] is SphereCollider,
            "Use one centered SphereCollider trigger per target, as in the training scene.");
        var a = (SphereCollider)aRacer.targetColliders[0];
        var b = (SphereCollider)bRacer.targetColliders[0];
        Require(Vector3.Distance(a.transform.TransformPoint(a.center), aRacer.target.position) <= mirrorDistanceTolerance &&
            Vector3.Distance(b.transform.TransformPoint(b.center), bRacer.target.position) <= mirrorDistanceTolerance,
            "Target sphere centers must match their target Transform positions.");
        Vector3 sa = a.transform.lossyScale, sb = b.transform.lossyScale;
        float ra = a.radius * Mathf.Max(Mathf.Abs(sa.x), Mathf.Abs(sa.y), Mathf.Abs(sa.z));
        float rb = b.radius * Mathf.Max(Mathf.Abs(sb.x), Mathf.Abs(sb.y), Mathf.Abs(sb.z));
        Require(ra > 0f && Mathf.Abs(ra - rb) <= mirrorDistanceTolerance,
            "Target sphere radii must be equal in world metres.");
    }

    bool TrySpawn(out Vector3 p, out Vector3 h)
    {
        float radius = Mathf.Max(TargetRadius(aRacer), TargetRadius(bRacer)) + spawnClearance;
        float side = Mathf.Sign(Vector3.Dot(aRacer.start - planePoint, planeNormal));
        for (int i = 0; i < maximumSpawnAttempts; i++)
        {
            p = trainingTargetSpawnBox.transform.TransformPoint(MLocomotionAgent.BoxSample(
                trainingTargetSpawnBox.center, trainingTargetSpawnBox.size,
                new Vector3(UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value)));
            h = MirrorPoint(p);
            // Keep each target in its lane and away from the opposing target.
            if (Vector3.Dot(p - planePoint, planeNormal) * side <= radius) continue;
            if (!ValidTarget(p, aRacer.start, radius) || !ValidTarget(h, bRacer.start, radius)) continue;
            if (Mathf.Abs(Vector3.Distance(p, aRacer.start) - Vector3.Distance(h, bRacer.start)) > mirrorDistanceTolerance) continue;
            return true;
        }
        p = h = Vector3.zero;
        return false;
    }

    bool ValidTarget(Vector3 point, Vector3 start, float radius)
    {
        float distance = Vector3.Distance(start, point), height = point.y - start.y;
        if (distance < minimumTargetDistance || distance > maximumTargetDistance ||
            height < minimumTargetHeight || height > maximumTargetHeight ||
            !MLocomotionAgent.BoxContainsSphere(trainingTargetSpawnBox, point, radius)) return false;
        // Never start in contact with either animal.
        foreach (var c in aRacer.colliders)
            if (c.enabled && Vector3.Distance(c.ClosestPoint(point), point) <= radius) return false;
        foreach (var c in bRacer.colliders)
            if (c.enabled && Vector3.Distance(c.ClosestPoint(point), point) <= radius) return false;
        int count = Physics.OverlapSphereNonAlloc(point, radius, overlaps, obstacleLayers, QueryTriggerInteraction.Ignore);
        if (count == overlaps.Length) return false;
        for (int i = 0; i < count; i++) if (IsObstacle(overlaps[i])) return false;
        Vector3 delta = point - start;
        count = Physics.SphereCastNonAlloc(start, radius, delta.normalized, casts, distance,
            obstacleLayers, QueryTriggerInteraction.Ignore);
        if (count == casts.Length) return false;
        for (int i = 0; i < count; i++) if (IsObstacle(casts[i].collider)) return false;
        return true;
    }

    bool IsObstacle(Collider collider)
    {
        if (!collider || collider == trainingTargetSpawnBox) return false;
        if (collider.attachedRigidbody == aRacer.body || collider.attachedRigidbody == bRacer.body) return false;
        return !collider.transform.IsChildOf(aRacer.target) && !collider.transform.IsChildOf(bRacer.target);
    }

    void IgnoreBetween(Collider[] first, Collider[] second)
    {
        foreach (var a in first) foreach (var b in second)
        {
            ignoredPairs.Add(new CollisionPair { a = a, b = b, ignored = Physics.GetIgnoreCollision(a, b) });
            Physics.IgnoreCollision(a, b, true);
        }
    }

    void Fail(string error)
    {
        State = ComparisonState.Stopped;
        message = error;
        Debug.LogError("Manatee comparison: " + error, this);
    }

    void OnDisable()
    {
        // Never silently resume training if the evaluation manager is disabled.
        State = ComparisonState.Stopped;
        message = "Manager disabled. Restart Play to start a new session.";
        foreach (var pair in ignoredPairs)
            if (pair.a && pair.b) Physics.IgnoreCollision(pair.a, pair.b, pair.ignored);
        ignoredPairs.Clear();
    }

    void OnGUI()
    {
        if (!showStatistics) return;
        if (textStyle == null)
        {
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            textStyle.normal.textColor = Color.white;
            titleStyle = new GUIStyle(textStyle) { fontSize = 18, fontStyle = FontStyle.Bold };
        }
        Matrix4x4 saved = GUI.matrix;
        float scale = Mathf.Max(0.3f, Mathf.Min(panelScale, Screen.width / 470f, Screen.height / 610f));
        GUI.matrix = Matrix4x4.Scale(Vector3.one * scale);
        GUILayout.BeginArea(new Rect(panelPosition.x, panelPosition.y, 440, 580), GUI.skin.box);
        GUILayout.Label($"ROUND {round:00} — {State}", titleStyle);
        GUILayout.Label($"Model A {winsA}  |  Model B {winsB}  |  Draws {draws}", textStyle);
        if (showLiveTimer) GUILayout.Label($"Simulation time: {clock:F2} s", textStyle);
        if (round > 0) GUILayout.Label($"Start distances: {ModelAInitialDistance:F3} / {ModelBInitialDistance:F3} m  (Δ {InitialDistanceDifference:F5})", textStyle);
        if (aRacer != null && bRacer != null)
        {
            ColoredLabel($"Model A: {(aRacer.finished ? aRacer.arrival.ToString("F2") + " s — Finished" : UnfinishedStatus())}", ModelAColor);
            ColoredLabel($"Model B: {(bRacer.finished ? bRacer.arrival.ToString("F2") + " s — Finished" : UnfinishedStatus())}", ModelBColor);
            GUILayout.Label("First arrival: " + (!aRacer.finished && !bRacer.finished ? "Pending" :
                aRacer.finished && bRacer.finished && aRacer.arrival == bRacer.arrival ? "Simultaneous" :
                aRacer.finished && (!bRacer.finished || aRacer.arrival < bRacer.arrival) ? "Model A" : "Model B"), textStyle);
            if (aRacer.finished && bRacer.finished)
            {
                ColoredLabel("WINNER: " + winner, Color.green);
                GUILayout.Label($"Difference: {Mathf.Abs(aRacer.arrival - bRacer.arrival):F2} s", textStyle);
            }
            else GUILayout.Label("Difference / winner: pending second arrival", textStyle);
            GUILayout.Space(8);
            GUILayout.Label($"TOTAL RESULTS — {completed} completed", titleStyle);
            if (completed > 0)
            {
                ColoredLabel($"Model A wins: {winsA} ({100f * winsA / completed:F1}%)  |  Average {sumA / completed:F2}s  |  Best {bestA:F2}s", ModelAColor);
                ColoredLabel($"Model B wins: {winsB} ({100f * winsB / completed:F1}%)  |  Average {sumB / completed:F2}s  |  Best {bestB:F2}s", ModelBColor);
                GUILayout.Label($"Draws: {draws} ({100f * draws / completed:F1}%)", textStyle);
            }
            else GUILayout.Label("Averages / best times: no completed rounds", textStyle);
            ColoredLabel("CURRENT LEADER: " + (winsA == winsB ? "TIED" : winsA > winsB ? "Model A" : "Model B"), Color.green);
        }
        GUILayout.Label(message, textStyle);
        if (initialized && round == 0 && State == ComparisonState.Preparing &&
            GUILayout.Button("Start comparison")) StartComparison();
        GUILayout.EndArea();
        GUI.matrix = saved;
    }

    string UnfinishedStatus() => State == ComparisonState.Stopped ? "Stopped" : $"{clock:F2} s";

    void ColoredLabel(string value, Color color)
    {
        Color saved = GUI.contentColor;
        GUI.contentColor = color;
        GUILayout.Label(value, textStyle);
        GUI.contentColor = saved;
    }

    void OnDrawGizmos()
    {
        if (!showGizmos || !trainingTargetSpawnBox) return;
        Matrix4x4 matrix = Gizmos.matrix;
        Color color = Gizmos.color;
        Gizmos.matrix = trainingTargetSpawnBox.transform.localToWorldMatrix;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(trainingTargetSpawnBox.center, trainingTargetSpawnBox.size);
        Gizmos.matrix = matrix;
        if (initialized && targetA && targetB)
        {
            Gizmos.color = ModelAColor; Gizmos.DrawLine(aRacer.start, targetA.position);
            Gizmos.color = ModelBColor; Gizmos.DrawLine(bRacer.start, targetB.position);
            Gizmos.color = Color.green;
            Gizmos.DrawRay(planePoint, planeNormal * 2f);
        }
        Gizmos.color = color;
    }
}
