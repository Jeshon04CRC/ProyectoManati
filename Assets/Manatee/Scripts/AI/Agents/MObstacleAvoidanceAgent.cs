using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using EpisodeResult = MLocomotionMetrics.EpisodeResult;

/// <summary>
/// The manatee's ML-Agents agent. It runs the joint <c>ManateeLocomotionAudioVisual</c> policy (swimming,
/// obstacle avoidance, head gaze and auditory attention) in every scene of the project.
/// </summary>
/// <remarks>
/// <para><b>Observations (76):</b> 28 locomotion values from <see cref="ManateeLocomotionAgentBase"/>, then
/// <see cref="MHeadGazeController.LearnedObservationCount"/> (36) gaze values, then
/// <see cref="MAuditoryAttentionController.ObservationCount"/> (12) hearing values. Three ray-perception sensors
/// (low, middle, high; 21 values each) are added by their own components.</para>
/// <para><b>Actions (8 continuous):</b> 0-4 locomotion (see base class), 5-6 head yaw/pitch, 7 auditory attention.</para>
/// <para>On top of the base locomotion rewards it adds a collision cost (from <see cref="ObstacleTrainingManager"/>),
/// obstacle-aware target spawning and optional floor-approach episodes.</para>
/// </remarks>
[RequireComponent(typeof(MSwimMotor), typeof(MLocomotionMetrics))]
public class MObstacleAvoidanceAgent : ManateeLocomotionAgentBase
{
    ObstacleTrainingManager avoidance;
    string blockedCategory;
    float collisionTotal;

    /// <summary>Head gaze channel. Required by the joint policy.</summary>
    public MHeadGazeController gaze;

    /// <summary>Auditory channel. Assigned at runtime by <see cref="MAuditoryTrainingSetup"/> or the scene.</summary>
    [System.NonSerialized] public MAuditoryAttentionController auditory;

    /// <summary>When true the 12 auditory observations and the attention action are part of the policy.</summary>
    public bool jointAuditoryPolicy;

    /// <summary>True when the gaze channel is part of the policy (a gaze controller is assigned).</summary>
    public bool CombinedPolicy => gaze;

    /// <summary>Training option: every fifth episode places a stationary target on the walkable floor.</summary>
    [Tooltip("Place one stationary target on the walkable floor every five episodes.")]
    public bool trainFloorApproach;

    MBottomContact floorContact;
    int floorPhase;
    bool floorEpisode;
    float closestHorizontalDistance;
    float floorProgressBonus;

    /// <summary>Vector observation size: base locomotion plus the enabled gaze and auditory blocks.</summary>
    public override int ObservationCount => base.ObservationCount +
        (CombinedPolicy ? MHeadGazeController.LearnedObservationCount : 0) +
        (jointAuditoryPolicy ? MAuditoryAttentionController.ObservationCount : 0);

    /// <summary>Raised after the capture reward and metrics are recorded. Subscribers may move the target.</summary>
    public event System.Action<MObstacleAvoidanceAgent, Transform> TargetReached;

    /// <summary>Checks that the joint policy has its auditory and gaze channels, then runs the base initialization.</summary>
    public override void Initialize()
    {
        if (jointAuditoryPolicy && (!auditory || !CombinedPolicy))
            throw new System.InvalidOperationException("Joint policy requires the scene 01 auditory setup and combined gaze.");
        base.Initialize();
    }

    /// <summary>Validates floor training, binds the <see cref="ObstacleTrainingManager"/> and initializes the gaze channel.</summary>
    protected override void ConfigureAgent()
    {
        if (trainFloorApproach)
        {
            floorPhase = Random.Range(0, 5);
            floorContact = Motor.bottomContact ? Motor.bottomContact : Motor.GetComponent<MBottomContact>();
            if (!targetSpawnBox || !Motor.enableBottomWalking || !floorContact || floorContact.floorLayers.value == 0)
                throw new System.InvalidOperationException("Floor training requires a spawn box, bottom walking and configured floor layers.");
        }
        avoidance = GetComponent<ObstacleTrainingManager>();
        if (!avoidance || !avoidance.enabled)
            throw new System.InvalidOperationException("MObstacleAvoidanceAgent requires an enabled ObstacleTrainingManager.");
        avoidance.ValidateSetup(this, bodyCollider, GetComponent<DecisionRequester>());
        if (gaze) gaze.InitializeGaze(this);
    }

    /// <summary>Decides whether this episode is a floor-approach episode; those always use a static target.</summary>
    protected override bool AllowsMovingTarget()
    {
        floorEpisode = trainFloorApproach && !IsActivityPreview && !IsAscentLesson &&
            !HasFoodTrainingTarget && episodeNumber % 5 == floorPhase;
        return !floorEpisode;
    }

    /// <summary>Classifies the obstacle between start and target and resets the per-episode avoidance counters.</summary>
    protected override void OnTargetSpawned(Vector3 destination)
    {
        blockedCategory = avoidance.BlockerCategory(startPosition, destination, spawnObstacleLayers);
        collisionTotal = 0f;
        closestHorizontalDistance = Vector3.ProjectOnPlane(destination - startPosition, Vector3.up).magnitude;
        floorProgressBonus = 0f;
        if (trainFloorApproach && Academy.Instance.IsCommunicatorOn)
            Academy.Instance.StatsRecorder.Add("Locomotion/FloorTargetFraction", floorEpisode ? 1f : 0f);
    }

    /// <summary>Resets the gaze and auditory channels at the start of each episode.</summary>
    protected override void OnEpisodeStarted()
    {
        if (gaze) gaze.ResetGaze();
        if (auditory) auditory.ResetAttention();
    }

    /// <summary>Registers target contact and charges the collision cost for obstacles on the spawn-obstacle layers.</summary>
    void OnCollisionEnter(Collision other)
    {
        RegisterTargetContact(other.collider);
        if (ExternalEvaluation || !episodeActive || !SpawnObstacle(other.collider) ||
            (spawnObstacleLayers.value & (1 << other.collider.gameObject.layer)) == 0) return;
        obstacleContacts++;
        float penalty = -Mathf.Max(0f, avoidance.contactCost);
        collisionTotal += penalty;
        AddReward(penalty);
    }

    /// <summary>Adds the avoidance statistics (collision reward and clean captures per obstacle category).</summary>
    protected override void RecordEpisode(EpisodeResult result, float terminalReward)
    {
        base.RecordEpisode(result, terminalReward);
        if (result != EpisodeResult.Interrupted)
        {
            Academy.Instance.StatsRecorder.Add("Avoidance/CollisionReward", collisionTotal);
            if (blockedCategory != null)
                Academy.Instance.StatsRecorder.Add("Avoidance/CleanCapture/" + blockedCategory,
                    result == EpisodeResult.Captured && obstacleContacts == 0 && avoidance.PassedBlocker(body.position) ? 1f : 0f);
        }
    }

    /// <summary>For floor episodes, validates the open-water approach point above the target and the final descent separately.</summary>
    protected override bool ResolveSpawnApproach(Vector3 point, float radius, out Vector3 approach)
    {
        // The floor can lie just below the sampling box used for open-water targets.
        approach = point;
        if (!floorEpisode) return true;
        float margin = bodyCollider.bounds.extents.y + avoidance.clearancePadding + .1f;
        approach.y = Mathf.Max(point.y + margin, targetSpawnBox.bounds.min.y + margin + radius);
        return ClearSpawnPath(approach, point, radius);
    }

    /// <summary>Accepts a spawn only when the avoidance manager finds a swimmable route to it.</summary>
    protected override bool HasSpawnRoute(Vector3 reference, Vector3 approach, float radius) =>
        avoidance.HasRoute(reference, approach, spawnWaterVolume, spawnObstacleLayers);

    /// <summary>Precomputes the route grid before target sampling.</summary>
    protected override void PrepareSpawnSampling() =>
        avoidance.PrepareRoutes(spawnWaterVolume, spawnObstacleLayers);

    /// <summary>For floor episodes, drops the sampled point onto a walkable floor surface.</summary>
    /// <returns><c>false</c> when no floor or only a too-steep slope lies below the point.</returns>
    protected override bool AdjustSpawnPoint(ref Vector3 point, float radius)
    {
        if (!floorEpisode) return true;
        Bounds box = targetSpawnBox.bounds;
        Vector3 top = new Vector3(point.x, box.max.y, point.z);
        if (!Physics.Raycast(top, Vector3.down, out var hit, box.size.y + bodyCollider.bounds.size.y,
            floorContact.floorLayers, QueryTriggerInteraction.Ignore) ||
            hit.normal.y < Mathf.Cos(floorContact.maxFloorSlope * Mathf.Deg2Rad)) return false;
        point = hit.point + hit.normal * radius;
        return true;
    }

    /// <summary>Writes locomotion values, then gaze, then hearing. This order must match the trained ONNX input.</summary>
    public override void CollectObservations(VectorSensor sensor)
    {
        base.CollectObservations(sensor);
        if (CombinedPolicy) gaze.CollectObservations(sensor);
        if (jointAuditoryPolicy) auditory.CollectObservations(sensor);
    }

    /// <summary>Routes actions 5-7 to the gaze and hearing controllers in their trained order.</summary>
    /// <param name="actions">Continuous action buffer of the policy.</param>
    /// <param name="steering">Body steering command, used by the auditory reward to detect body-first turns.</param>
    protected override void ApplyAdditionalActions(ActionSegment<float> actions, float steering)
    {
        if (jointAuditoryPolicy) auditory.Apply(actions[7], actions[5], actions[6], steering);
        if (CombinedPolicy) gaze.Apply(actions[5], actions[6]);
    }

    /// <summary>Releases the gaze rig when the agent is disabled.</summary>
    protected override void OnDisable()
    {
        base.OnDisable();
        if (gaze) gaze.Release();
    }

    /// <summary>On floor episodes the target only counts once the manatee is walking on the bottom.</summary>
    protected override bool AllowsCapture => !floorEpisode || Motor.IsBottomWalking;

    /// <summary>Breathing, rest and interest tasks are disabled during floor episodes.</summary>
    protected override bool AllowsOpenWaterTasks => !floorEpisode;

    /// <summary>Re-classifies the blocking obstacle when the active target changes mid-episode.</summary>
    protected override void OnActiveTargetChanged(Vector3 destination) =>
        blockedCategory = avoidance.BlockerCategory(body.position, destination, spawnObstacleLayers);

    /// <summary>Floor episodes: rewards horizontal progress made while walking on the bottom (bounded when budgets are active).</summary>
    protected override void RewardAdditionalProgress()
    {
        if (!floorEpisode) return;
        float horizontal = Vector3.ProjectOnPlane(previousTargetPosition - body.position, Vector3.up).magnitude;
        float advance = Mathf.Max(0f, closestHorizontalDistance - horizontal);
        if (Motor.IsBottomWalking)
        {
            float bonus = UsesBoundedProgress ?
                Mathf.Min(Mathf.Max(0f, 0.18f - floorProgressBonus), 0.035f * advance) : 0.15f * advance;
            floorProgressBonus += bonus;
            AddReward(bonus);
        }
        closestHorizontalDistance = Mathf.Min(closestHorizontalDistance, horizontal);
    }

    /// <summary>Manual control: base locomotion heuristic with neutral head and attention actions.</summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        base.Heuristic(in actionsOut);
        var a = actionsOut.ContinuousActions;
        if (CombinedPolicy) a[5] = a[6] = 0f;
        if (jointAuditoryPolicy) a[7] = 0f;
    }

    /// <summary>Invokes <see cref="TargetReached"/>.</summary>
    protected override void RaiseTargetReached(Transform target) =>
        TargetReached?.Invoke(this, target);
}
