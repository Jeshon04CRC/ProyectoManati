using System.Collections.Generic;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;
using EpisodeResult = MLocomotionMetrics.EpisodeResult;
using EpisodeMetrics = MLocomotionMetrics.EpisodeMetrics;

/// <summary>
/// Base ML-Agents agent for the manatee: locomotion observations and actions, target spawning and pursuit,
/// capture detection, reward shaping, per-episode metrics and the training activities (breathing, rest,
/// points of interest and food).
/// </summary>
/// <remarks>
/// <para><b>Observations (25 or 28):</b> local goal direction (3), goal distance / 60 m (1), local velocity (3),
/// yaw rate (1), smoothed motor command (5), tail state (5), flipper state (7) and, when
/// <see cref="observeTargetRelativeVelocity"/> is on, the target velocity relative to the body (3).</para>
/// <para><b>Actions (5 continuous, [-1, 1]):</b> 0 effort, 1 cadence, 2 steering, 3 vertical (ascend/descend),
/// 4 two-flipper thrust. Subclasses may append more actions through <see cref="ApplyAdditionalActions"/>.</para>
/// <para><b>Episodes:</b> in training the agent owns its episodes (spawn a target, swim to it, end on capture,
/// timeout or distance failure). Scripted scenes call <see cref="ConfigureEvaluation"/> so that an external
/// controller owns the goal and the episode boundaries while the policy keeps swimming.</para>
/// <para>Most reward weights can be overridden from the trainer YAML through ML-Agents environment parameters
/// (see <c>ConfigureRewardTuning</c> and the configs in <c>Assets/Manatee/MLAgents/Configs</c>).</para>
/// </remarks>
public abstract class ManateeLocomotionAgentBase : Agent
{
    /// <summary>Editor preview mode that forces one training activity instead of the normal mix.</summary>
    internal enum ActivityPreview
    {
        [InspectorName("Mixed")] Mixed,
        [InspectorName("Breathing")] Breathing,
        [InspectorName("Point of interest")] FixedInterest
    }

    // ── Main references ─────────────────────────────────────────
    // Keep trainingTarget outside the PhysicsRoot hierarchy.
    /// <summary>Swim motor that receives the commands. Resolved from this GameObject when left empty.</summary>
    public MSwimMotor motor;
    MSwimMotor resolvedMotor;
    /// <summary>The assigned or auto-resolved swim motor.</summary>
    public MSwimMotor Motor => motor ? motor : resolvedMotor;
    /// <summary>Goal the manatee swims to. Must not be part of the manatee hierarchy.</summary>
    public Transform trainingTarget;
    /// <summary>Breathing-ascent training task (surface, delays, rewards).</summary>
    [Header("Breathing training")]
    [SerializeField] MBreathTrainingTask breathingTraining = new MBreathTrainingTask();
    float previousBreathDistance, bestBreathHeightError, breathAscentMetres, episodeAscentReward;
    float breathAt = float.PositiveInfinity;
    float breathingSeconds, breathStartDistance, breathProgressMetres;
    int breathLesson;
    bool breathEpisode, reachedBreathSurface, breathedThisEpisode;
    /// <summary>True during the dedicated ascent lesson of breathing training.</summary>
    protected bool IsAscentLesson => breathLesson == 1;
    /// <summary>Rest and point-of-interest training task.</summary>
    [Header("Rest and point of interest")]
    [SerializeField] MLocomotionTrainingActivities trainingActivities = new MLocomotionTrainingActivities();
    /// <summary>Enables rest/interest training episodes (set by <see cref="MAuditoryTrainingSetup"/>).</summary>
    internal bool AdditionalTrainingEnabled { get; set; }
    /// <summary>Activity forced by the Inspector preview buttons.</summary>
    internal ActivityPreview PreviewTask { get; set; }
    /// <summary>True when an Inspector preview forces a specific activity.</summary>
    protected bool IsActivityPreview => PreviewTask != ActivityPreview.Mixed;
    MVisualInterest ActiveInterest => trainingActivities.ActiveInterest;
    /// <summary>True while a lettuce or grazing target from <see cref="MTrainingActivityBreaks"/> is the goal.</summary>
    protected bool HasFoodTrainingTarget => activityBreaks && activityBreaks.FoodTarget;
    /// <summary>Current goal transform: food target, point of interest or the training target.</summary>
    Transform ActiveTarget => HasFoodTrainingTarget ? activityBreaks.FoodTarget :
        ActiveInterest ? ActiveInterest.transform : trainingTarget;
    /// <summary>World position observed as the goal (breathing column, body position while resting, food or target).</summary>
    Vector3 GoalPosition => breathingTraining.IsPending ? breathingTraining.PolicyPosition(body.position) :
        trainingActivities.IsResting ? body.position :
        HasFoodTrainingTarget ? activityBreaks.FoodGoal : ActiveTarget.position;
    /// <summary>Episode time limit; food episodes get extra time proportional to the start distance.</summary>
    float TargetEpisodeSeconds => HasFoodTrainingTarget ?
        Mathf.Max(episodeSeconds, 12f + startDistance / Mathf.Max(0.3f, Motor.maxForwardSpeed * 0.7f)) :
        episodeSeconds;
    /// <summary>True when a breathing surface can be resolved for breathing training.</summary>
    internal bool HasBreathTrainingSurface => Motor && breathingTraining.ResolveSurface(Motor.BreathVisual);
    // ── Target sampling at episode start ─────────────────
    /// <summary>Legacy curriculum sampling (used only without a spawn box): distance range, half-angle and height.</summary>
    [Header("Targets")]
    public float minDistance = 3f;
    public float maxDistance = 5f;
    public float targetAngle = 60f;
    public float targetHeight = 1f;
    /// <summary>Box in which targets are sampled uniformly. Takes priority over the legacy curriculum settings.</summary>
    [Header("Target spawn box")]
    [Tooltip("Full-volume uniform spawning. When assigned, this box takes priority over training stages and legacy distance/angle settings.")]
    public BoxCollider targetSpawnBox;
    /// <summary>Minimum distance between the start position and a new target (0 = no limit).</summary>
    [Header("Spawn validity (world metres; zero distance limit = unrestricted)")]
    [Min(0f)] public float minimumSpawnDistance;
    /// <summary>Maximum distance between the start position and a new target (0 = no limit).</summary>
    [Min(0f)] public float maximumSpawnDistance;
    /// <summary>Maximum height difference between the start position and a new target (0 = no limit).</summary>
    [Min(0f)] public float maximumSpawnHeightDifference;
    /// <summary>Optional water volume used to validate spawns and routes. Without it the spawn box must be fully underwater.</summary>
    [Tooltip("Optional water volume. Without it, the spawn box must itself be placed entirely in water.")]
    public BoxCollider spawnWaterVolume;
    /// <summary>Extra clearance around the target collider when testing spawn overlaps.</summary>
    [Tooltip("Extra clearance outside the target collider's enclosing sphere.")]
    [Min(0f)] public float spawnClearance = 0.05f;
    /// <summary>Layers treated as obstacles by spawning, route checks and the collision cost.</summary>
    public LayerMask spawnObstacleLayers = ~0;
    /// <summary>Maximum random samples per target before giving up.</summary>
    [Min(1)] public int spawnSamplingAttempts = 512;
    /// <summary>Draws the spawn box, the current target and the failure radius.</summary>
    public bool showSpawnGizmos = true;
    /// <summary>Draws the most recent spawn positions.</summary>
    public bool showSpawnHistory = true;
    /// <summary>Human-readable result of the last spawn attempt (shown in the custom Inspector).</summary>
    public string SpawnStatus { get; private set; }
    /// <summary>Samples needed for the last successful spawn.</summary>
    public int LastSpawnAttempts { get; private set; }
    /// <summary>Recent spawn positions for gizmos.</summary>
    protected readonly Queue<Vector3> spawnHistory = new Queue<Vector3>();
    float waypointRetryTime;
    /// <summary>Splits the spawn box into lower/middle/upper bands and keeps their sample counts at the configured quotas.</summary>
    [Header("Balanced height sampling (new training)")]
    public bool balancedHeightSampling;
    /// <summary>Normalized vertical range of the spawn box that can be sampled (0 = bottom, 1 = top).</summary>
    [Tooltip("Normalized box Y limits, bottom=0 and top=1.")]
    public Vector2 spawnHeightRange = new Vector2(0f, 1f);
    /// <summary>Normalized top of the lower and middle height bands.</summary>
    [Range(0.01f, 0.98f)] public float lowerBandTop = 0.333333f;
    [Range(0.02f, 0.99f)] public float middleBandTop = 0.666667f;
    /// <summary>Relative quotas for the lower/middle/upper bands. Zero disables a band.</summary>
    [Tooltip("Relative quotas: lower / middle / upper. Zero disables a band.")]
    public Vector3 heightBandWeights = Vector3.one;
    /// <summary>Alternates static and moving targets to keep both kinds balanced.</summary>
    public bool balanceStaticMovingEpisodes;
    /// <summary>Keeps a moving target inside the height band it was spawned in.</summary>
    public bool keepMovingTargetInBand = true;
    /// <summary>Height band of the current target (-1 when not using balanced sampling).</summary>
    public int CurrentHeightBand { get; private set; } = -1;
    /// <summary>Number of targets spawned in each height band.</summary>
    public int LowerSpawnCount => staticBandCounts[0] + movingBandCounts[0];
    public int MiddleSpawnCount => staticBandCounts[1] + movingBandCounts[1];
    public int UpperSpawnCount => staticBandCounts[2] + movingBandCounts[2];
    readonly int[] staticBandCounts = new int[3], movingBandCounts = new int[3];
    int movingEpisodes, stationaryEpisodes;
    int requestedSpawnBand = -1;
    /// <summary>Counts of rejected samples by reason (bounds, distance, body overlap, obstacle, path).</summary>
    public string SpawnRejections { get; private set; }
    int rejectBounds, rejectDistance, rejectBody, rejectObstacle, rejectPath;
    /// <summary>Legacy progressive curriculum (only without a spawn box).</summary>
    [Header("Progressive capture training")]
    [Tooltip("Used only without a Target Spawn Box. An assigned box always samples its full valid volume.")]
    public bool useTrainingStages;
    /// <summary>Curriculum stage used outside training (no trainer connected).</summary>
    [Range(0, 3)] public int previewTrainingStage;
    /// <summary>Curriculum stage of the current episode.</summary>
    public int CurrentTrainingStage { get; private set; }
    string targetSector;
    /// <summary>Probability that an episode uses a moving target, and its base speed in m/s.</summary>
    [Header("Moving target episodes")]
    [Range(0f, 1f)] public float movingTargetProbability = 0f;
    [Min(0f)] public float movingTargetSpeed = 0.35f;
    /// <summary>Samples the moving-target speed from <see cref="movingTargetSpeedRange"/>.</summary>
    [Header("Pursuit target motion (new training)")]
    public bool randomizeMovingTargetSpeed;
    /// <summary>Range of moving-target speeds in m/s.</summary>
    public Vector2 movingTargetSpeedRange = new Vector2(0.15f, 0.55f);
    /// <summary>Caps lower-band targets below bottom-walking speed as well as swim speed.</summary>
    [Tooltip("Cap lower-band targets below bottom walking speed as well as swim speed.")]
    public bool limitLowerTargetsToWalkingSpeed = true;
    /// <summary>Maximum target speed as a fraction of the manatee's top speed.</summary>
    [Range(0.1f, 0.9f)] public float targetSpeedMotorFraction = 0.65f;
    /// <summary>Probability that a moving target picks a waypoint at its current height.</summary>
    [Range(0f, 1f)] public float horizontalWaypointProbability = 0.5f;
    /// <summary>Vertical speed cap (m/s) and acceleration (m/s²) of moving targets.</summary>
    [Min(0.01f)] public float maximumTargetVerticalSpeed = 0.18f;
    [Min(0.01f)] public float targetAcceleration = 0.4f;
    /// <summary>Appends the target's relative velocity (3 values, 28 observations total). Must match the trained model.</summary>
    [Header("Observation contract")]
    [Tooltip("False: original 25 observations. True: append 3 relative velocity values; requires a NEW 28-input model.")]
    public bool observeTargetRelativeVelocity;
    /// <summary>Speed of the moving target in the current episode.</summary>
    public float EpisodeTargetSpeed { get; private set; }
    Vector3 targetMotionVelocity;
    /// <summary>True when the current target moves.</summary>
    public bool IsMovingTarget { get; private set; }
    /// <summary>Current world velocity of the target (also set externally in evaluation mode).</summary>
    public Vector3 TargetVelocity { get; private set; }
    Vector3 targetWaypointLocal;
    /// <summary>Target position at the previous physics step (rewards compare against this snapshot).</summary>
    protected Vector3 previousTargetPosition;
    // ── Capture by contact or fallback distance ───────
    /// <summary>Collider that counts as touching the target. Resolved from the target when empty.</summary>
    [Header("Capture (immediate contact)")]
    [Tooltip("Auto-resolved on TrainingTarget if unassigned. Prefer a trigger collider.")]
    public Collider targetContactCollider;
    Collider resolvedTargetCollider;
    Collider TargetCollider => targetContactCollider ? targetContactCollider : resolvedTargetCollider;
    Collider ActiveTargetCollider => ActiveInterest ? ActiveInterest.visibilityCollider : TargetCollider;
    /// <summary>Fallback capture distance when the target has no usable collider.</summary>
    [Tooltip("Fallback distance only when the target has no usable collider.")]
    public float successRadius = 0.6f;
    /// <summary>Base rewards: per metre of approach, per-second time cost, capture reward and failure cost.</summary>
    [Header("Reward sections")]
    [Min(0f)] public float approachRewardPerMetre = 0.05f;
    [Min(0f)] public float timePenaltyPerSecond = 0.005f;
    [Min(0f)] public float captureReward = 1f;
    [Min(0f)] public float failurePenalty = 0.1f;
    /// <summary>Rewards correcting height and heading early during the approach.</summary>
    [Header("Coordinated approach rewards (requires policy fine-tuning)")]
    public bool enableApproachShaping = false;
    /// <summary>Reward per metre of height error removed and per unit of heading improvement.</summary>
    [Min(0f)] public float heightProgressRewardPerMetre = 0.3f;
    [Min(0f)] public float headingProgressReward = 0.15f;
    /// <summary>Small ongoing costs for leaving height or heading errors uncorrected.</summary>
    [Tooltip("Small ongoing cost for leaving height error uncorrected; capped at 2 metres.")]
    [Min(0f)] public float heightDelayPenalty = 0.02f;
    [Min(0f)] public float headingDelayPenalty = 0.015f;
    /// <summary>Adds a bonus for new progress made along the direct 3D path.</summary>
    [Header("Straight 3D approach (requires policy fine-tuning)")]
    public bool enableStraightPathReward = false;
    /// <summary>Bonus per metre of fresh progress on the straight path.</summary>
    [Tooltip("Extra reward for new progress aligned with the direct 3D path. Added to approach reward, never a path penalty.")]
    [Min(0f)] public float straightPathBonusPerMetre = 0.01f;
    /// <summary>Lateral deviation (m) tolerated before the straight-path bonus is attenuated.</summary>
    [Min(0f)] public float straightPathTolerance = 0.25f;
    /// <summary>Enables pursuit progress, travel, action-change, turn and reversal costs.</summary>
    [Header("Efficient pursuit and smooth controls (new training)")]
    public bool enableEfficiencyShaping;
    /// <summary>Reward per metre closed on a moving target.</summary>
    [Min(0f)] public float pursuitProgressRewardPerMetre = 0.03f;
    /// <summary>Multiplier on the time cost during moving-target episodes.</summary>
    [Min(1f)] public float movingTimePenaltyMultiplier = 2f;
    /// <summary>Cost per metre travelled beyond the progress actually made.</summary>
    [Min(0f)] public float excessTravelPenaltyPerMetre = 0.005f;
    /// <summary>Cost per squared change between consecutive actions.</summary>
    [Min(0f)] public float actionChangePenalty = 0.001f;
    /// <summary>Action change magnitude counted as an abrupt action in the metrics.</summary>
    [Min(0f)] public float abruptActionThreshold = 1f;
    /// <summary>Cost per second of swimming with sustained high tail effort and cadence.</summary>
    [Tooltip("Cost per second of swimming with high effort and cadence.")]
    [SerializeField, Min(0f)] float tailHighEffortCostPerSecond = 0.035f;
    float episodeTailCost, swimSeconds, effortIntegral, cadenceIntegral, highEffortSeconds, restSeconds;
    float episodeProgressBudget, episodeDockBudget, episodeFoodCaptureReward;
    float episodeTimeCost, episodeActionCost, episodeFailureCost;
    float episodeBreathBudget, episodeBreathAscentCap, episodeBreathCompletion, episodeBreathTimeout;
    float episodeTurnCost, episodeReversalCost, episodeTravelCost, episodeMovingTimeMultiplier;
    float episodeBreathColumnRadius, episodeBreathLateralCost;
    float episodeYawDegrees, breathYawDegrees, breathHorizontalMetres, lastSteeringRequest;
    float progressMetres, previousDockQuality;
    /// <summary>Scale applied to gaze and auditory shaping rewards (environment parameter <c>attention_reward_fraction</c>).</summary>
    internal float AttentionTrainingRewardScale { get; private set; } = 1f;
    /// <summary>True when progress rewards are capped by a per-episode budget.</summary>
    protected bool UsesBoundedProgress => episodeProgressBudget > 0f;
    float efficiencyTotal, cumulativeClosing, bestClosing;
    float speedIntegral, speedSquaredIntegral, peakAcceleration, targetTravel;
    float actionVariation;
    /// <summary>Per-episode counters written to the metrics.</summary>
    protected int actionSamples, abruptActions, obstacleContacts;
    Vector3 lastVelocity;
    Vector4 lastAction;
    float lastPairedAction;
    bool hasLastAction;
    MLocomotionMetrics resolvedMetrics;
    /// <summary>Episode metrics recorder (added automatically if missing).</summary>
    public MLocomotionMetrics metrics
    {
        get
        {
            if (!resolvedMetrics)
                resolvedMetrics = GetComponent<MLocomotionMetrics>();
            // Existing objects may predate the required component.
            if (!resolvedMetrics)
                resolvedMetrics = gameObject.AddComponent<MLocomotionMetrics>();
            return resolvedMetrics;
        }
    }
    /// <summary>Elapsed time of the current episode in seconds.</summary>
    public float CurrentEpisodeSeconds => elapsed;
    /// <summary>Cumulative reward of the current episode.</summary>
    public float CurrentEpisodeReward => GetCumulativeReward();
    // ── Episode duration and failure distance ────────────────────────
    /// <summary>Episode time limit in seconds.</summary>
    [Header("Episode")]
    public float episodeSeconds = 45f;
    /// <summary>The episode fails when the manatee gets farther than this from the target.</summary>
    public float failureDistance = 12f;
    /// <summary>Keeps swimming after captures without episode time or step limits (distance failures still apply).</summary>
    [Header("Session Settings")]
    [Tooltip("Continue after capture without episode time or step limits. Distance failures still apply.")]
    public bool infiniteSession = false;
    bool captureLatched;
    float sessionCaptureReward;
    int savedMaxStep;
    bool sessionStepLimitOverridden;
    // ── Internal episode state ─────────────────────────────────────
    /// <summary>Physics body of the manatee.</summary>
    protected Rigidbody body;
    /// <summary>Position of the body when the agent was initialized (episodes restart here).</summary>
    protected Vector3 startPosition;
    Quaternion startRotation;
    float previousDistance;
    float elapsed;
    /// <summary>Main physical collider of the manatee.</summary>
    protected Collider bodyCollider;
    /// <summary>True while an episode is running; true when target contact was detected this step.</summary>
    protected bool episodeActive, contactPending;
    /// <summary>Number of episodes started.</summary>
    protected int episodeNumber;
    float approachTotal, timeTotal, startDistance, closestDistance, travelledMetres, peakSpeed;
    Vector3 previousBodyPosition;
    Vector3 previousForward;
    float heightTotal, headingTotal;
    float pathTotal, pathDeviationIntegral, peakPathDeviation;
    Vector3 episodePathOrigin;
    float cumulativeApproachProgress, bestApproachProgress;
    bool ready;
    MTrainingActivityBreaks activityBreaks;
    int maxStepBeforeActivity;
    /// <summary>True while a rule-driven training activity (feeding, grazing, rest) owns the motor.</summary>
    internal bool TrainingActivityInProgress { get; private set; }
    /// <summary>True while the policy should not request decisions (training activity or breathing).</summary>
    internal bool PolicyPaused => TrainingActivityInProgress || breathingTraining.IsBreathing;

    // Evaluation owns episode boundaries; policy observations/actions stay unchanged.
    /// <summary>True when an external controller (VR experiment, showcase) owns the goal and episode boundaries.</summary>
    public bool ExternalEvaluation { get; private set; }
    /// <summary>True when the body touched the evaluation goal since the last check.</summary>
    public bool EvaluationContact => contactPending;
    bool evaluationPause;
    bool evaluationRuleControl;
    float evaluationEffort, evaluationSteering;
    /// <summary>
    /// Switches to evaluation mode: cancels training tasks, disables episode limits and makes
    /// <paramref name="target"/> the goal. The policy keeps choosing the swimming actions.
    /// </summary>
    public void ConfigureEvaluation(Transform target)
    {
        CancelTrainingActivity();
        if (activityBreaks) activityBreaks.EndSession();
        breathingTraining.Reset();
        trainingActivities.Reset();
        ExternalEvaluation = true;
        episodeActive = false;
        trainingTarget = target;
        targetContactCollider = target.GetComponentInChildren<Collider>();
        MaxStep = 0;
        IsMovingTarget = false;
        TargetVelocity = Vector3.zero;
    }

    /// <summary>Supplies world-space goal velocity for the next pursuit observation.</summary>
    public void SetExternalTargetVelocity(Vector3 velocity)
    {
        if (!ExternalEvaluation) return;
        TargetVelocity = velocity;
        IsMovingTarget = velocity.sqrMagnitude > 0.0001f;
    }

    /// <summary>Starts or stops the evaluation episode and clears pending capture contact.</summary>
    public void SetEvaluationRunning(bool running)
    {
        if (evaluationPause)
        {
            evaluationPause = false;
            if (Motor) Motor.SetTrainingRest(false);
        }
        episodeActive = running;
        contactPending = false;
        if (!running && Motor) Motor.Stop();
    }

    /// <summary>Lets scripted rules take the motor (<c>true</c>) or gives it back to the policy (<c>false</c>).</summary>
    internal void SetEvaluationRuleControl(bool active)
    {
        if (!ExternalEvaluation || evaluationRuleControl == active) return;
        evaluationRuleControl = active;
        if (active) SetEvaluationRunning(false);
    }

    /// <summary>Pauses the evaluation episode while holding a gentle swim command.</summary>
    internal void SetEvaluationPause(float effort, float steering = 0f)
    {
        if (!ExternalEvaluation || !Motor) return;
        episodeActive = contactPending = false;
        evaluationPause = true;
        evaluationEffort = effort;
        evaluationSteering = steering;
        Motor.SetTrainingRest(true);
        Motor.SetCommand(effort, 0.04f, steering, 0f);
    }

    /// <summary>Removes the step limit in infinite sessions and restores it otherwise.</summary>
    void ApplySessionLimits(int academyStep)
    {
        if (ExternalEvaluation || TrainingActivityInProgress) return;
        if (infiniteSession)
        {
            if (!sessionStepLimitOverridden)
            {
                savedMaxStep = MaxStep;
                sessionStepLimitOverridden = true;
            }
            MaxStep = 0;
        }
        else RestoreSessionStepLimit();
    }

    /// <summary>Restores the <c>MaxStep</c> value saved by <see cref="ApplySessionLimits"/>.</summary>
    void RestoreSessionStepLimit()
    {
        if (!sessionStepLimitOverridden) return;
        if (!ExternalEvaluation) MaxStep = savedMaxStep;
        sessionStepLimitOverridden = false;
    }

    // Pure deterministic geometry, sampled uniformly with three independent [0,1] inputs.
    /// <summary>Maps normalized samples onto the curriculum stage's target angle, height and distance ranges.</summary>
    public static Vector3 LessonOffset(int stage, float angleSample, float heightSample, float distanceSample)
    {
        float signX = angleSample < 0.5f ? -1f : 1f;
        float signY = heightSample < 0.5f ? -1f : 1f;
        float angle = stage == 2 ? signX * Mathf.Lerp(40f, 100f, Mathf.Abs(2f * angleSample - 1f)) :
            (2f * angleSample - 1f) * (stage == 0 ? 20f : stage == 1 ? 35f : 120f);
        float height = stage == 1 ? signY * Mathf.Lerp(1.8f, 2.8f, Mathf.Abs(2f * heightSample - 1f)) :
            (2f * heightSample - 1f) * (stage == 0 ? 0.4f : stage == 2 ? 0.8f : 3f);
        float distance = Mathf.Lerp(3f, stage < 2 ? 5f : 7f, distanceSample);
        return new Vector3(Mathf.Sin(angle * Mathf.Deg2Rad) * distance, height,
            Mathf.Cos(angle * Mathf.Deg2Rad) * distance);
    }

    // Evaluate both poses against one target snapshot: target motion is not progress.
    // Excess travel is nonnegative by the triangle inequality, including retreat.
    /// <summary>Returns incremental lateral and excess-travel costs for the latest movement segment.</summary>
    public static Vector2 StraightPathCosts(Vector3 before, Vector3 after,
        Vector3 origin, Vector3 target)
    {
        float progress = (target - before).magnitude - (target - after).magnitude;
        float excessTravel = Mathf.Max(0f, (after - before).magnitude - progress);
        Vector3 segment = target - origin;
        float t = segment.sqrMagnitude > 0.000001f ?
            Mathf.Clamp01(Vector3.Dot(after - origin, segment) / segment.sqrMagnitude) : 0f;
        float deviation = (after - (origin + segment * t)).magnitude;
        return new Vector2(excessTravel, deviation);
    }

    /// <summary>Tracks path deviation and adds the straight-path bonus for fresh progress.</summary>
    void RewardStraightPath(float dt)
    {
        // A moving target has no fixed episode corridor: use local pursuit efficiency.
        Vector2 costs = StraightPathCosts(previousBodyPosition, body.position,
            IsMovingTarget ? previousBodyPosition : episodePathOrigin, previousTargetPosition);
        pathDeviationIntegral += costs.y * dt;
        peakPathDeviation = Mathf.Max(peakPathDeviation, costs.y);
        float progress = (previousTargetPosition - previousBodyPosition).magnitude -
            (previousTargetPosition - body.position).magnitude;
        float freshProgress = NewApproachProgress(progress,
            ref cumulativeApproachProgress, ref bestApproachProgress);
        if (!enableStraightPathReward) return;
        float pathWeight = UsesBoundedProgress ? Mathf.Min(1f, 8f / Mathf.Max(1f, startDistance)) : 1f;
        float reward = StraightPathBonus(freshProgress, progress,
            (body.position - previousBodyPosition).magnitude, IsMovingTarget ? 0f : costs.y,
            straightPathTolerance) * Mathf.Max(0f, straightPathBonusPerMetre) * pathWeight;
        pathTotal += reward;
        AddReward(reward);
    }

    // Only a new net-progress record earns a bonus. Retreating and returning to
    // the same point cannot repeatedly collect positive line-following rewards.
    /// <summary>Tracks net progress and returns only the amount by which it exceeded its previous best.</summary>
    public static float NewApproachProgress(float progress, ref float cumulative, ref float best)
    {
        cumulative += progress;
        float fresh = Mathf.Max(0f, cumulative - best);
        best = Mathf.Max(best, cumulative);
        return fresh;
    }

    /// <summary>Converts progress to reward while keeping the total within the current budget.</summary>
    public static float BoundedProgressReward(float metres, float referenceDistance, float budget, ref float total)
    {
        float scale = Mathf.Max(4f, referenceDistance);
        float previous = Mathf.Clamp(total / scale, -1f, 1f);
        total += metres;
        return budget * (Mathf.Clamp(total / scale, -1f, 1f) - previous);
    }

    /// <summary>Measures yaw cost after crediting steering that reduces the target bearing error.</summary>
    public static float ExcessTurnRadians(float yawDegrees, float errorBefore, float errorAfter, float bearingWeight)
    {
        float travelled = Mathf.Abs(yawDegrees);
        float useful = Mathf.Clamp(errorBefore - errorAfter, 0f, travelled) * Mathf.Clamp01(bearingWeight);
        return (travelled - useful) * Mathf.Deg2Rad;
    }

    /// <summary>Normalizes steering reversals above the dead zone using the smaller magnitude of the two commands.</summary>
    public static float SteeringReversalStrength(float before, float after)
    {
        if (before * after >= 0f) return 0f;
        return Mathf.Clamp01((Mathf.Min(Mathf.Abs(before), Mathf.Abs(after)) - 0.15f) / 0.85f);
    }

    /// <summary>Rewards fresh progress along the direct path, attenuated by lateral deviation.</summary>
    public static float StraightPathBonus(float freshProgress, float progress,
        float travel, float deviation, float tolerance)
    {
        if (travel <= 0.000001f || progress <= 0f) return 0f;
        float alignment = Mathf.Clamp01(progress / travel);
        float width = Mathf.Max(0.01f, tolerance);
        float corridorQuality = 1f / (1f + Mathf.Max(0f, deviation - width) / width);
        return Mathf.Max(0f, freshProgress) * alignment * alignment * corridorQuality;
    }

    // Compare both poses against the same target snapshot. Moving the target
    // must not manufacture progress. Heading is horizontal: looking up is not yaw.
    /// <summary>Measures reduction in height error and improvement in horizontal heading toward the same target.</summary>
    public static Vector2 ApproachProgress(Vector3 before, Vector3 after,
        Vector3 forwardBefore, Vector3 forwardAfter, Vector3 target)
    {
        float height = Mathf.Abs(target.y - before.y) - Mathf.Abs(target.y - after.y);
        Vector3 bearing = Vector3.ProjectOnPlane(target - before, Vector3.up);
        Vector3 oldHeading = Vector3.ProjectOnPlane(forwardBefore, Vector3.up);
        Vector3 newHeading = Vector3.ProjectOnPlane(forwardAfter, Vector3.up);
        float heading = bearing.sqrMagnitude > 0.01f && oldHeading.sqrMagnitude > 0.01f &&
            newHeading.sqrMagnitude > 0.01f ?
            Vector3.Dot(newHeading.normalized, bearing.normalized) -
            Vector3.Dot(oldHeading.normalized, bearing.normalized) : 0f;
        return new Vector2(height, heading);
    }

    /// <summary>Rewards early height and heading correction (when <see cref="enableApproachShaping"/> is on).</summary>
    void RewardCoordinatedApproach(float dt)
    {
        Vector3 forward = body.rotation * Vector3.forward;
        if (enableApproachShaping)
        {
            Vector2 progress = ApproachProgress(previousBodyPosition, body.position,
                previousForward, forward, previousTargetPosition);
            float height = progress.x * Mathf.Max(0f, heightProgressRewardPerMetre) -
                Mathf.Min(2f, Mathf.Abs(previousTargetPosition.y - body.position.y)) *
                Mathf.Max(0f, heightDelayPenalty) * dt;
            Vector3 bearing = Vector3.ProjectOnPlane(previousTargetPosition - body.position, Vector3.up);
            float misalignment = bearing.sqrMagnitude > 0.01f ?
                1f - Vector3.Dot(Vector3.ProjectOnPlane(forward, Vector3.up).normalized, bearing.normalized) : 0f;
            float heading = (episodeTurnCost > 0f ? 0f : progress.y * Mathf.Max(0f, headingProgressReward)) -
                misalignment * Mathf.Max(0f, headingDelayPenalty) * dt;
            if (UsesBoundedProgress)
            {
                height *= 0.25f;
                heading *= 0.25f;
            }
            if (episodeTurnCost > 0f) heading *= Mathf.InverseLerp(0.35f, 1.6f, bearing.magnitude);
            heightTotal += height;
            headingTotal += heading;
            AddReward(height + heading);
        }
        previousForward = forward;
    }

    /// <summary>Charges yaw that does not reduce the bearing error to the goal.</summary>
    void RewardTurnEfficiency(Vector3 goal, bool ascending)
    {
        if (episodeTurnCost <= 0f) return;
        Vector3 before = Vector3.ProjectOnPlane(previousForward, Vector3.up);
        Vector3 after = Vector3.ProjectOnPlane(body.rotation * Vector3.forward, Vector3.up);
        Vector3 bearing = Vector3.ProjectOnPlane(goal - previousBodyPosition, Vector3.up);
        float yaw = Vector3.Angle(before, after);
        float weight = Mathf.InverseLerp(0.35f, 1.6f, bearing.magnitude);
        float excess = ExcessTurnRadians(yaw, Vector3.Angle(before, bearing), Vector3.Angle(after, bearing), weight);
        float cost = -episodeTurnCost * excess * (ascending ? 1.6f : 1f);
        AddReward(cost);
        efficiencyTotal += cost;
        episodeYawDegrees += yaw;
        if (ascending) breathYawDegrees += yaw;
    }

    /// <summary>Registers trigger contact with the target.</summary>
    protected void OnTriggerEnter(Collider other) { RegisterTargetContact(other); }
    /// <summary>Registers trigger contact with the target.</summary>
    protected void OnTriggerStay(Collider other) { RegisterTargetContact(other); }
    /// <summary>Marks the target as touched when <paramref name="other"/> is the active target collider.</summary>
    protected void RegisterTargetContact(Collider other)
    {
        // Finish on the next FixedUpdate, never teleport the body inside a physics callback.
        if (!isActiveAndEnabled || !episodeActive || HasFoodTrainingTarget || breathingTraining.IsPending ||
            trainingActivities.IsResting || !other)
            return;
        Transform goal = ActiveTarget;
        if (other == ActiveTargetCollider || (goal && other.transform.IsChildOf(goal))) contactPending = true;
    }

    /// <summary>True when contact was registered or the body overlaps the target.</summary>
    bool TouchingTarget(float centerDistance)
    {
        return contactPending || OverlappingTarget(centerDistance);
    }

    /// <summary>Physics overlap test between the body and the target (distance fallback without a collider).</summary>
    bool OverlappingTarget(float centerDistance)
    {
        Collider goalCollider = ActiveTargetCollider;
        if (bodyCollider && bodyCollider.enabled && goalCollider &&
            goalCollider.enabled && goalCollider.gameObject.activeInHierarchy)
            return Physics.ComputePenetration(bodyCollider, bodyCollider.transform.position,
                bodyCollider.transform.rotation, goalCollider, goalCollider.transform.position,
                goalCollider.transform.rotation, out _, out _);
        return centerDistance <= Mathf.Max(0f, successRadius);
    }

    /// <summary>Applies the terminal reward, records metrics and ends the episode.</summary>
    void FinishEpisode(EpisodeResult result, float terminalReward)
    {
        if (!episodeActive) return;
        episodeActive = false;
        AddReward(terminalReward);
        RecordEpisode(result, terminalReward);
        if (activityBreaks && !infiniteSession && !IsActivityPreview) activityBreaks.QueueAfterEpisode();
        if (HasFoodTrainingTarget)
        {
            activityBreaks.RecordFoodEpisode(result == EpisodeResult.Captured);
            EndEpisode();
            return;
        }
        Transform reachedTarget = ActiveTarget;
        if (result == EpisodeResult.Captured && ActiveInterest)
        {
            // The next episode can reuse and reposition the marker.
            try { RaiseTargetReached(reachedTarget); }
            finally { EndEpisode(); }
            return;
        }
        EndEpisode();
        // In normal mode the usual reset happens first; an optional respawner can then
        // place the next goal without having its position overwritten by OnEpisodeBegin.
        if (result == EpisodeResult.Captured) NotifyTargetReached(reachedTarget, true);
    }

    /// <summary>Records a capture and raises the target-reached event; optionally starts a new target leg.</summary>
    void NotifyTargetReached(Transform reachedTarget, bool newEpisode = false)
    {
        Vector3 before = trainingTarget.position;
        RaiseTargetReached(reachedTarget);
        if (trainingTarget && trainingTarget.position != before)
        {
            // Teleporting a goal must not produce progress reward or target velocity.
            previousTargetPosition = trainingTarget.position;
            previousDistance = Vector3.Distance(body.position, trainingTarget.position);
            if (newEpisode) startDistance = closestDistance = previousDistance;
            TargetVelocity = Vector3.zero;
            targetWaypointLocal = targetSpawnBox ?
                targetSpawnBox.transform.InverseTransformPoint(trainingTarget.position) : Vector3.zero;
            waypointRetryTime = 0f;
            episodePathOrigin = body.position;
            cumulativeApproachProgress = bestApproachProgress = 0f;
            previousForward = body.rotation * Vector3.forward;
        }
        contactPending = false;
    }

    /// <summary>Maps a unit sample in [0,1]³ to a point inside a box.</summary>
    public static Vector3 BoxSample(Vector3 center, Vector3 size, Vector3 unitSample)
    {
        return center + new Vector3((unitSample.x - 0.5f) * Mathf.Abs(size.x),
            (unitSample.y - 0.5f) * Mathf.Abs(size.y), (unitSample.z - 0.5f) * Mathf.Abs(size.z));
    }

    /// <summary>Radius of the sphere enclosing the target collider plus <see cref="spawnClearance"/>.</summary>
    float SpawnRadius()
    {
        float radius = Mathf.Max(0f, successRadius);
        if (TargetCollider is SphereCollider sphere)
        {
            Vector3 scale = sphere.transform.lossyScale;
            radius = sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)) +
                Vector3.Distance(sphere.transform.TransformPoint(sphere.center), trainingTarget.position);
        }
        else if (TargetCollider && TargetCollider.enabled)
            radius = TargetCollider.bounds.extents.magnitude +
                Vector3.Distance(TargetCollider.bounds.center, trainingTarget.position);
        return radius + Mathf.Max(0f, spawnClearance);
    }

    // Test all six transformed planes, not the world-space AABB. Matrix row
    // lengths convert a world sphere radius to local margins, including scaled parents.
    /// <summary>Tests whether a world-space sphere fits within all six planes of the transformed box.</summary>
    public static bool BoxContainsSphere(BoxCollider box, Vector3 point, float radius)
    {
        if (!box || Mathf.Abs(box.transform.localToWorldMatrix.determinant) < 0.000001f) return false;
        Matrix4x4 inverse = box.transform.worldToLocalMatrix;
        Vector3 local = inverse.MultiplyPoint3x4(point) - box.center;
        Vector3 half = box.size * 0.5f;
        for (int axis = 0; axis < 3; axis++)
        {
            Vector4 row = inverse.GetRow(axis);
            float margin = Mathf.Max(0f, radius) * new Vector3(row.x, row.y, row.z).magnitude;
            if (Mathf.Abs(local[axis]) + margin > Mathf.Abs(half[axis]) + 0.00001f) return false;
        }
        return true;
    }

    /// <summary>True when <paramref name="collider"/> is on an obstacle layer and not part of the manatee or the target.</summary>
    protected bool SpawnObstacle(Collider collider)
    {
        return collider && collider != targetSpawnBox && collider != spawnWaterVolume &&
            collider != TargetCollider && !collider.transform.IsChildOf(trainingTarget) &&
            collider.attachedRigidbody != body && !collider.transform.IsChildOf(transform);
    }

    /// <summary>True when a sphere can sweep from <paramref name="from"/> to <paramref name="to"/> without hitting obstacles.</summary>
    protected bool ClearSpawnPath(Vector3 from, Vector3 to, float radius)
    {
        Vector3 delta = to - from;
        if (delta.sqrMagnitude < 0.000001f) return true;
        foreach (var hit in Physics.SphereCastAll(from, Mathf.Max(0.001f, radius), delta.normalized,
            delta.magnitude, spawnObstacleLayers, QueryTriggerInteraction.Ignore))
            if (SpawnObstacle(hit.collider)) return false;
        return true;
    }

    /// <summary>Attempts to place a valid target in the requested vertical sampling band.</summary>
    public bool TrySampleHeightBand(Vector3 reference, int band, out Vector3 point)
    {
        int previousBand = requestedSpawnBand;
        requestedSpawnBand = Mathf.Clamp(band, 0, 2);
        try { return TrySampleTargetPosition(reference, out point); }
        finally { requestedSpawnBand = previousBand; }
    }

    /// <summary>Uniform sample inside the allowed height range of the spawn box (local space).</summary>
    Vector3 SampleBoxLocal()
    {
        float y = Random.value;
        if (requestedSpawnBand >= 0)
        {
            Vector2 range = BandRange(requestedSpawnBand);
            y = Mathf.Lerp(range.x, range.y, y);
        }
        return BoxSample(targetSpawnBox.center, targetSpawnBox.size, new Vector3(Random.value, y, Random.value));
    }

    /// <summary>Normalized vertical range of a height band.</summary>
    public Vector2 BandRange(int band) => band == 0 ? new Vector2(spawnHeightRange.x, lowerBandTop) :
        band == 1 ? new Vector2(lowerBandTop, middleBandTop) : new Vector2(middleBandTop, spawnHeightRange.y);

    /// <summary>Height band (0 lower, 1 middle, 2 upper) that contains a world point.</summary>
    public int HeightBand(Vector3 worldPoint)
    {
        if (!targetSpawnBox || Mathf.Abs(targetSpawnBox.size.y) < 0.0001f) return -1;
        float y = (targetSpawnBox.transform.InverseTransformPoint(worldPoint).y - targetSpawnBox.center.y) /
            Mathf.Abs(targetSpawnBox.size.y) + 0.5f;
        return y < lowerBandTop ? 0 : y < middleBandTop ? 1 : 2;
    }

    // Deficit quotas preserve proportions AFTER rejection; unreachable strata never silently disappear.
    /// <summary>Chooses the eligible height band most below its weighted sampling quota.</summary>
    public static int SelectHeightQuota(int[] counts, Vector3 weights, float tieSample)
    {
        float sum = weights.x + weights.y + weights.z;
        if (sum <= 0f) return -1;
        int total = counts[0] + counts[1] + counts[2];
        int selected = -1, start = Mathf.Min(2, Mathf.FloorToInt(Mathf.Clamp01(tieSample) * 3f));
        float best = float.NegativeInfinity;
        for (int j = 0; j < 3; j++)
        {
            int i = (start + j) % 3;
            if (weights[i] <= 0f) continue;
            float deficit = weights[i] / sum * (total + 1) - counts[i];
            if (deficit > best + 0.00001f) { best = deficit; selected = i; }
        }
        return selected;
    }

    /// <summary>Decides whether the next episode uses a moving target.</summary>
    bool ChooseMovingEpisode()
    {
        float probability = Mathf.Clamp01(movingTargetProbability);
        if (probability <= 0f) return false;
        if (probability >= 1f) return true;
        float total = movingEpisodes + stationaryEpisodes + 1;
        float difference = probability * total - movingEpisodes -
            ((1f - probability) * total - stationaryEpisodes);
        return Mathf.Abs(difference) < 0.00001f ? Random.value < probability : difference > 0f;
    }

    /// <summary>Moves a moving target towards random waypoints inside the spawn box with limited speed and acceleration.</summary>
    protected void MoveTarget(float dt)
    {
        TargetVelocity = Vector3.zero;
        if (!IsMovingTarget || !targetSpawnBox || dt <= 0f) return;
        Vector3 before = trainingTarget.position;
        Vector3 waypoint = targetSpawnBox.transform.TransformPoint(targetWaypointLocal);
        waypointRetryTime -= dt;
        if ((before - waypoint).sqrMagnitude < 0.000001f)
        {
            if (waypointRetryTime > 0f) return;
            waypointRetryTime = 1f;
            requestedSpawnBand = balancedHeightSampling && keepMovingTargetInBand ? CurrentHeightBand : -1;
            bool valid = TrySampleTargetPosition(body.position, out waypoint);
            requestedSpawnBand = -1;
            if (!valid) return;
            if (randomizeMovingTargetSpeed && Random.value < horizontalWaypointProbability) waypoint.y = before.y;
            if (!ValidSpawn(waypoint, body.position, SpawnRadius()) ||
                !ClearSpawnPath(before, waypoint, SpawnRadius())) return;
            targetWaypointLocal = targetSpawnBox.transform.InverseTransformPoint(waypoint);
        }
        // A straight segment between points inside a box remains inside it, even
        // with rotated/scaled boxes. Speed is measured in world metres per second.
        Vector3 next;
        if (randomizeMovingTargetSpeed)
        {
            Vector3 desired = (waypoint - before).normalized * EpisodeTargetSpeed;
            desired.y = Mathf.Clamp(desired.y, -maximumTargetVerticalSpeed, maximumTargetVerticalSpeed);
            targetMotionVelocity = Vector3.MoveTowards(targetMotionVelocity, desired, targetAcceleration * dt);
            Vector3 displacement = targetMotionVelocity * dt;
            Vector3 remaining = waypoint - before;
            for (int axis = 0; axis < 3; axis++)
                if (Mathf.Sign(displacement[axis]) == Mathf.Sign(remaining[axis]) &&
                    Mathf.Abs(displacement[axis]) > Mathf.Abs(remaining[axis])) displacement[axis] = remaining[axis];
            next = before + displacement;
        }
        else next = Vector3.MoveTowards(before, waypoint, Mathf.Max(0f, EpisodeTargetSpeed) * dt);
        float radius = SpawnRadius();
        if ((balancedHeightSampling && keepMovingTargetInBand && HeightBand(next) != CurrentHeightBand) ||
            !BoxContainsSphere(targetSpawnBox, next, radius) ||
            (spawnWaterVolume && !BoxContainsSphere(spawnWaterVolume, next, radius)) ||
            !ClearSpawnPath(before, next, radius))
        {
            targetWaypointLocal = targetSpawnBox.transform.InverseTransformPoint(before);
            targetMotionVelocity = Vector3.zero;
            return;
        }
        targetTravel += Vector3.Distance(before, next);
        trainingTarget.position = next;
        TargetVelocity = (trainingTarget.position - before) / dt;
    }

    /// <summary>Failure distance, enlarged so that the start distance never triggers an immediate failure.</summary>
    float EffectiveFailureDistance()
    {
        if (!targetSpawnBox) return failureDistance;
        Vector3 worldSize = Vector3.Scale(targetSpawnBox.size, targetSpawnBox.transform.lossyScale);
        Vector3 center = targetSpawnBox.transform.TransformPoint(targetSpawnBox.center);
        // A box placed farther away must not produce an immediate failed episode.
        return Mathf.Max(failureDistance, Vector3.Distance(startPosition, center) +
            2f * worldSize.magnitude + 1f);
    }

    /// <summary>Draws the spawn box, the active target, the failure radius and the spawn history.</summary>
    protected void OnDrawGizmos()
    {
        if (!showSpawnGizmos) return;
        if (Application.isPlaying && episodeActive && trainingTarget && body && enableStraightPathReward)
        {
            Color savedColor = Gizmos.color;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(IsMovingTarget ? body.position : episodePathOrigin, GoalPosition);
            Gizmos.color = savedColor;
        }
        if (!targetSpawnBox) return;
        Matrix4x4 oldMatrix = Gizmos.matrix;
        Color oldColor = Gizmos.color;
        Gizmos.matrix = targetSpawnBox.transform.localToWorldMatrix;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(targetSpawnBox.center, targetSpawnBox.size);
        if (balancedHeightSampling)
        {
            for (int band = 0; band < 3; band++)
            {
                Vector2 range = BandRange(band);
                Vector3 size = targetSpawnBox.size;
                Vector3 center = targetSpawnBox.center;
                center.y += ((range.x + range.y) * 0.5f - 0.5f) * size.y;
                size.y *= range.y - range.x;
                Gizmos.color = band == 0 ? Color.cyan : band == 1 ? Color.yellow : Color.magenta;
                Gizmos.DrawWireCube(center, size);
            }
        }
        Gizmos.matrix = oldMatrix;
        Gizmos.color = oldColor;
        if (showSpawnHistory)
        {
            Gizmos.color = Color.green;
            foreach (var point in spawnHistory) Gizmos.DrawWireSphere(point, 0.15f);
            Gizmos.color = oldColor;
        }
    }

    /// <summary>Applies the distance, height, water, overlap and route checks to a candidate target.</summary>
    bool ValidSpawn(Vector3 point, Vector3 reference, float radius)
    {
        if (!ResolveSpawnApproach(point, radius, out Vector3 approach)) { rejectPath++; return false; }
        if (targetSpawnBox && !BoxContainsSphere(targetSpawnBox, approach, radius)) { rejectBounds++; return false; }
        if (spawnWaterVolume && !BoxContainsSphere(spawnWaterVolume, point, radius)) { rejectBounds++; return false; }
        float distance = Vector3.Distance(reference, point);
        if (distance < Mathf.Max(0f, minimumSpawnDistance) ||
            (maximumSpawnDistance > 0f && distance > maximumSpawnDistance) ||
            (maximumSpawnHeightDifference > 0f && Mathf.Abs(point.y - reference.y) > maximumSpawnHeightDifference)) { rejectDistance++; return false; }
        // Independent of obstacle mask, never spawn overlapping the physical animal.
        if (bodyCollider && bodyCollider.enabled &&
            Vector3.Distance(bodyCollider.ClosestPoint(point), point) <= radius) { rejectBody++; return false; }
        foreach (var collider in Physics.OverlapSphere(point, Mathf.Max(0.001f, radius),
            spawnObstacleLayers, QueryTriggerInteraction.Ignore))
            if (SpawnObstacle(collider)) { rejectObstacle++; return false; }
        if (!HasSpawnRoute(reference, approach, radius)) { rejectPath++; return false; }
        return true;
    }

    /// <summary>Returns the point that must be reachable by route before accepting <paramref name="point"/> (subclass hook).</summary>
    protected virtual bool ResolveSpawnApproach(Vector3 point, float radius, out Vector3 approach)
    {
        approach = point;
        return true;
    }

    /// <summary>True when the manatee can reach <paramref name="approach"/> from <paramref name="reference"/>.</summary>
    protected abstract bool HasSpawnRoute(Vector3 reference, Vector3 approach, float radius);
    /// <summary>Raises the subclass target-reached event.</summary>
    protected abstract void RaiseTargetReached(Transform target);

    /// <summary>Resolves the motor, body, collider and target, validates the spawn settings and stores the start position.</summary>
    public override void Initialize()
    {
        resolvedMotor = GetComponent<MSwimMotor>();
        if (GetComponent<DecisionRequester>() is MTrainingDecisionRequester)
            activityBreaks = GetComponent<MTrainingActivityBreaks>();
        Motor.EnsureReady();
        body = Motor.Body;
        bodyCollider = body.GetComponent<Collider>();
        ConfigureAgent();
        var behavior = GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
        if (behavior && behavior.BrainParameters.VectorObservationSize != ObservationCount)
            throw new System.InvalidOperationException("Observation mismatch: set Vector Observation Size to " +
                ObservationCount + " and assign a model trained for that contract.");
        if (randomizeMovingTargetSpeed && (movingTargetSpeedRange.x <= 0f ||
            movingTargetSpeedRange.y < movingTargetSpeedRange.x || maximumTargetVerticalSpeed <= 0f ||
            targetAcceleration <= 0f || Motor.maxForwardSpeed <= 0f ||
            (limitLowerTargetsToWalkingSpeed && Motor.enableBottomWalking && Motor.bottomMaxSpeed <= 0f)))
            throw new System.InvalidOperationException("Pursuit requires ordered positive target speeds, acceleration and usable motor speeds.");
        if (balancedHeightSampling && (!targetSpawnBox ||
            Vector3.Dot(targetSpawnBox.transform.up, Vector3.up) < 0.999f ||
            spawnHeightRange.x < 0f || spawnHeightRange.y > 1f ||
            spawnHeightRange.x >= lowerBandTop || lowerBandTop >= middleBandTop ||
            middleBandTop >= spawnHeightRange.y || heightBandWeights.x < 0f ||
            heightBandWeights.y < 0f || heightBandWeights.z < 0f || heightBandWeights.sqrMagnitude <= 0f))
            throw new System.InvalidOperationException("Balanced spawn needs an upright box, ordered height limits and nonnegative nonzero weights.");
        if (!trainingTarget ||
            trainingTarget == transform ||
            trainingTarget.IsChildOf(transform))
        {
            throw new System.InvalidOperationException(
                "Assign a TrainingTarget that is outside the manatee hierarchy.");
        }
        startPosition = body.position;
        resolvedTargetCollider = trainingTarget.GetComponentInChildren<Collider>();
        startRotation = body.rotation;
        if (targetSpawnBox && (targetSpawnBox.transform == transform ||
            targetSpawnBox.transform.IsChildOf(transform) ||
            targetSpawnBox.transform == trainingTarget ||
            targetSpawnBox.transform.IsChildOf(trainingTarget)))
            throw new System.InvalidOperationException("Target Spawn Box must be outside the animal and target.");
        // Apply before Academy checks MaxStep, even when toggled during Play.
        Academy.Instance.AgentPreStep -= ApplySessionLimits;
        Academy.Instance.AgentPreStep += ApplySessionLimits;
        ApplySessionLimits(0);
        episodeNumber = 0;
        metrics.ResetSession();
        System.Array.Clear(staticBandCounts, 0, 3);
        System.Array.Clear(movingBandCounts, 0, 3);
        movingEpisodes = stationaryEpisodes = 0;
        ready = true;
    }

    /// <summary>Resets the body and episode state, then samples the next target (training episodes only).</summary>
    public override void OnEpisodeBegin()
    {
        if (!ready || ExternalEvaluation) return;
        CancelTrainingActivity();
        breathingTraining.Reset();
        trainingActivities.Reset();
        if (activityBreaks && !IsActivityPreview)
            activityBreaks.BeginSession(Motor, spawnObstacleLayers, Time.time);
        if (activityBreaks && !infiniteSession && !IsActivityPreview &&
            activityBreaks.TryBegin(trainingTarget, targetSpawnBox, Time.time))
        {
            BeginTrainingAnimation();
            return;
        }
        ResetEpisodeState();
        BeginTargetEpisode();
    }

    /// <summary>Resets the motor and visual state at the start of a training episode.</summary>
    void BeginTrainingAnimation()
    {
        TrainingActivityInProgress = true;
        maxStepBeforeActivity = MaxStep;
        MaxStep = 0;
    }

    /// <summary>Clears every per-episode accumulator.</summary>
    void ResetEpisodeState()
    {
        breathEpisode = reachedBreathSurface = breathedThisEpisode = false;
        breathAt = float.PositiveInfinity;
        breathAscentMetres = 0f;
        episodeYawDegrees = breathYawDegrees = breathHorizontalMetres = 0f;
        breathingSeconds = progressMetres = 0f;
        Motor.ResetMotor();
        body.position = startPosition;
        body.rotation = startRotation;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.WakeUp();
        episodeActive = false;
        IsMovingTarget = false;
        TargetVelocity = Vector3.zero;
    }

    /// <summary>Samples the target (or food/breath/interest task) and initializes progress tracking.</summary>
    void BeginTargetEpisode()
    {
        var parameters = Academy.Instance.EnvironmentParameters;
        ConfigureRewardTuning();
        breathLesson = !IsActivityPreview && HasBreathTrainingSurface ?
            Mathf.Clamp(Mathf.RoundToInt(parameters.GetWithDefault("breath_lesson", 0f)), 0, 2) : 0;
        episodeAscentReward = Mathf.Max(0f, parameters.GetWithDefault(
            "breath_ascent_reward_per_metre", breathingTraining.AscentRewardPerMetre));
        CurrentTrainingStage = useTrainingStages && !targetSpawnBox ? Mathf.Clamp(Mathf.RoundToInt(
            parameters.GetWithDefault("approach_stage", previewTrainingStage)), 0, 3) : -1;
        bool foodGoal = false;
        if (activityBreaks && activityBreaks.HasQueuedFood)
        {
            Physics.SyncTransforms();
            PrepareSpawnSampling();
            foodGoal = activityBreaks.TryPlaceFoodGoal(Motor, trainingTarget, targetSpawnBox, ReachableFoodGoal);
        }
        bool plannedMoving = AllowsMovingTarget() && !foodGoal && targetSpawnBox && (randomizeMovingTargetSpeed ? movingTargetSpeedRange.y > 0f : movingTargetSpeed > 0f) &&
            (balanceStaticMovingEpisodes ? ChooseMovingEpisode() : Random.value < Mathf.Clamp01(movingTargetProbability));
        requestedSpawnBand = balancedHeightSampling ?
            SelectHeightQuota(plannedMoving ? movingBandCounts : staticBandCounts, heightBandWeights, Random.value) : -1;
        Vector3 destination;
        if (foodGoal) destination = activityBreaks.FoodGoal;
        else if (!TrySampleTargetPosition(startPosition, out destination))
        {
            Motor.Stop();
            Debug.LogWarning(GetType().Name + ": " + SpawnStatus + " Episode paused; adjust the volume/filters and restart Play. No nearby fallback was used.", this);
            return;
        }
        OnTargetSpawned(destination);
        if (!foodGoal) trainingTarget.position = destination;
        if (spawnHistory.Count >= 128) spawnHistory.Dequeue();
        spawnHistory.Enqueue(destination);
        SetTargetSector(destination, startPosition, startRotation);
        IsMovingTarget = plannedMoving;
        CurrentHeightBand = HeightBand(destination);
        if (CurrentHeightBand >= 0)
            (IsMovingTarget ? movingBandCounts : staticBandCounts)[CurrentHeightBand]++;
        if (IsMovingTarget) movingEpisodes++; else stationaryEpisodes++;
        EpisodeTargetSpeed = randomizeMovingTargetSpeed ?
            Mathf.Min(Random.Range(Mathf.Max(0f, movingTargetSpeedRange.x),
                Mathf.Max(movingTargetSpeedRange.x, movingTargetSpeedRange.y)),
                Motor.maxForwardSpeed * Mathf.Clamp(targetSpeedMotorFraction, 0.1f, 0.9f)) : movingTargetSpeed;
        if (randomizeMovingTargetSpeed && limitLowerTargetsToWalkingSpeed &&
            CurrentHeightBand == 0 && Motor.enableBottomWalking)
            EpisodeTargetSpeed = Mathf.Min(EpisodeTargetSpeed, Motor.bottomMaxSpeed * targetSpeedMotorFraction);
        targetMotionVelocity = Vector3.zero;
        requestedSpawnBand = -1;
        TargetVelocity = Vector3.zero;
        targetWaypointLocal = targetSpawnBox ? targetSpawnBox.transform.InverseTransformPoint(destination) : Vector3.zero;
        waypointRetryTime = 0f;
        previousTargetPosition = destination;
        previousDistance = Vector3.Distance(body.position, destination);
        previousDockQuality = foodGoal ? activityBreaks.FoodDockQuality(body) : 0f;
        elapsed = 0f;
        captureLatched = false;
        sessionCaptureReward = 0f;
        episodeNumber++;
        episodeActive = true;
        OnEpisodeStarted();
        contactPending = false;
        approachTotal = timeTotal = travelledMetres = peakSpeed = 0f;
        startDistance = closestDistance = previousDistance;
        previousBodyPosition = body.position;
        previousForward = body.rotation * Vector3.forward;
        heightTotal = headingTotal = 0f;
        pathTotal = pathDeviationIntegral = peakPathDeviation = 0f;
        episodePathOrigin = body.position;
        cumulativeApproachProgress = bestApproachProgress = 0f;
        efficiencyTotal = cumulativeClosing = bestClosing = 0f;
        speedIntegral = speedSquaredIntegral = peakAcceleration = targetTravel = actionVariation = 0f;
        actionSamples = abruptActions = obstacleContacts = 0;
        hasLastAction = false;
        lastVelocity = Vector3.zero;
        swimSeconds = effortIntegral = cadenceIntegral = highEffortSeconds = restSeconds = 0f;
        episodeTailCost = Mathf.Max(0f, Academy.Instance.EnvironmentParameters.GetWithDefault(
            "tail_high_effort_cost_per_second", AdditionalTrainingEnabled ? tailHighEffortCostPerSecond : 0f));
        if (!foodGoal)
        {
            BeginBreathEpisode();
            BeginAdditionalTraining();
        }
    }

    /// <summary>Reads reward weights from the ML-Agents environment parameters (trainer YAML), with the Inspector values as defaults.</summary>
    void ConfigureRewardTuning()
    {
        var parameters = Academy.Instance.EnvironmentParameters;
        episodeProgressBudget = Mathf.Max(0f, parameters.GetWithDefault("navigation_progress_budget", 0f));
        episodeDockBudget = Mathf.Max(0f, parameters.GetWithDefault("food_alignment_budget", 0.22f));
        episodeFoodCaptureReward = Mathf.Max(0f, parameters.GetWithDefault("food_capture_reward", captureReward));
        episodeTimeCost = Mathf.Max(0f, parameters.GetWithDefault("task_time_cost_per_second", timePenaltyPerSecond));
        episodeActionCost = Mathf.Max(0f, parameters.GetWithDefault("task_action_change_cost", actionChangePenalty));
        episodeFailureCost = Mathf.Max(0f, parameters.GetWithDefault("task_failure_cost", failurePenalty));
        episodeTurnCost = Mathf.Max(0f, parameters.GetWithDefault("turn_excess_cost_per_radian", 0f));
        episodeReversalCost = Mathf.Max(0f, parameters.GetWithDefault("steering_reversal_cost", 0f));
        episodeTravelCost = Mathf.Max(0f, parameters.GetWithDefault("task_excess_travel_cost_per_metre", excessTravelPenaltyPerMetre));
        episodeMovingTimeMultiplier = Mathf.Max(1f, parameters.GetWithDefault("task_moving_time_multiplier", movingTimePenaltyMultiplier));
        episodeBreathBudget = Mathf.Max(0f, parameters.GetWithDefault("breath_progress_budget", 0f));
        episodeBreathAscentCap = Mathf.Max(0f, parameters.GetWithDefault("breath_ascent_reward_cap", float.MaxValue));
        episodeBreathCompletion = Mathf.Max(0f, parameters.GetWithDefault("breath_complete_reward", 0f));
        episodeBreathTimeout = Mathf.Max(1f, parameters.GetWithDefault("breath_timeout_seconds", episodeSeconds));
        episodeBreathColumnRadius = Mathf.Clamp(parameters.GetWithDefault("breath_column_radius", 0f), 0f, 2f);
        episodeBreathLateralCost = Mathf.Max(0f, parameters.GetWithDefault("breath_lateral_cost_per_metre", 0f));
        AttentionTrainingRewardScale = Mathf.Clamp01(parameters.GetWithDefault("attention_reward_fraction", 1f));
    }

    /// <summary>True when a food goal can be reached by route.</summary>
    bool ReachableFoodGoal(Vector3 goal)
    {
        float clearance = Mathf.Max(0.15f, Mathf.Min(bodyCollider.bounds.extents.x, bodyCollider.bounds.extents.y) * 0.65f);
        Vector3 approach = goal;
        BoxCollider volume = spawnWaterVolume ? spawnWaterVolume : targetSpawnBox;
        Bounds water = volume.bounds;
        float margin = bodyCollider.bounds.extents.y + 0.12f;
        approach.y = Mathf.Clamp(goal.y, water.min.y + margin, water.max.y - margin);
        if (!BoxContainsSphere(volume, approach, clearance)) return false;
        foreach (var obstacle in Physics.OverlapSphere(goal, clearance, spawnObstacleLayers, QueryTriggerInteraction.Ignore))
            if (SpawnObstacle(obstacle)) return false;
        return ClearSpawnPath(approach, goal, clearance) && HasSpawnRoute(startPosition, approach, clearance);
    }

    /// <summary>Writes the episode summary to <see cref="MLocomotionMetrics"/> and TensorBoard.</summary>
    protected virtual void RecordEpisode(EpisodeResult result, float terminalReward)
    {
        if (result != EpisodeResult.Interrupted && Academy.Instance.IsCommunicatorOn)
        {
            var stats = Academy.Instance.StatsRecorder;
            if (episodeTurnCost > 0f) stats.Add("Manatee/TotalYawDegrees", episodeYawDegrees);
            stats.Add("Breathing/EpisodeFraction", breathEpisode ? 1f : 0f);
            if (breathEpisode)
            {
                stats.Add("Breathing/AscentMetres", breathAscentMetres);
                stats.Add("Breathing/HorizontalMetres", breathHorizontalMetres);
                stats.Add("Breathing/YawDegrees", breathYawDegrees);
                stats.Add("Breathing/ReachedLowerSurface", reachedBreathSurface ? 1f : 0f);
                stats.Add("Breathing/CompletedCycle", breathedThisEpisode ? 1f : 0f);
                stats.Add("Breathing/TargetAfterBreath", result == EpisodeResult.Captured ? 1f : 0f);
            }
            if (trainingActivities.IsInterestEpisode)
            {
                stats.Add("FixedInterest/Switched", ActiveInterest ? 1f : 0f);
                stats.Add("FixedInterest/Capture", result == EpisodeResult.Captured ? 1f : 0f);
            }
            if (restSeconds > 0f) stats.Add("TrainingRest/Seconds", restSeconds);
            if (swimSeconds > 0f)
            {
                stats.Add("Tail/MeanEffort", effortIntegral / swimSeconds);
                stats.Add("Tail/MeanCadence", cadenceIntegral / swimSeconds);
                stats.Add("Tail/HighEffortFraction", highEffortSeconds / swimSeconds);
            }
        }
        var entry = new EpisodeMetrics {
            episode = episodeNumber, result = result, movingTarget = IsMovingTarget,
            duration = elapsed, totalReward = GetCumulativeReward(), approachReward = approachTotal,
            heightReward = heightTotal, headingReward = headingTotal,
            pathReward = pathTotal, meanPathDeviation = elapsed > 0f ? pathDeviationIntegral / elapsed : 0f,
            trainingStage = CurrentTrainingStage, targetSector = targetSector,
            peakPathDeviation = peakPathDeviation,
            timeReward = timeTotal, terminalReward = terminalReward + sessionCaptureReward, startDistance = startDistance,
            finalDistance = ActiveTarget ? Vector3.Distance(body.position,
                HasFoodTrainingTarget ? activityBreaks.FoodGoal : ActiveTarget.position) : previousDistance,
            closestDistance = closestDistance, travelledMetres = travelledMetres, peakSpeed = peakSpeed,
            heightBand = CurrentHeightBand, efficiencyReward = efficiencyTotal,
            meanSpeed = elapsed > 0f ? speedIntegral / elapsed : 0f,
            speedDeviation = elapsed > 0f ? Mathf.Sqrt(Mathf.Max(0f, speedSquaredIntegral / elapsed -
                Mathf.Pow(speedIntegral / elapsed, 2f))) : 0f,
            peakAcceleration = peakAcceleration, targetTravel = targetTravel,
            obstacleContacts = obstacleContacts, abruptActions = abruptActions,
            meanActionChange = actionSamples > 0 ? actionVariation / actionSamples : 0f,
            pathEfficiency = Mathf.Clamp01(startDistance / Mathf.Max(0.001f, travelledMetres)),
            targetSpeed = IsMovingTarget ? EpisodeTargetSpeed : 0f, observationCount = ObservationCount
        };
        metrics.Record(entry, this);
    }

    /// <summary>Attempts to sample a target from the spawn box or the configured legacy curriculum.</summary>
    public bool TrySampleTargetPosition(Vector3 reference, out Vector3 point)
    {
        point = reference;
        LastSpawnAttempts = 0;
        rejectBounds = rejectDistance = rejectBody = rejectObstacle = rejectPath = 0;
        Physics.SyncTransforms();
        PrepareSpawnSampling();
        float radius = SpawnRadius();
        for (int attempt = 0; attempt < Mathf.Clamp(spawnSamplingAttempts, 1, 100000); attempt++)
        {
            LastSpawnAttempts++;
            if (targetSpawnBox)
                point = targetSpawnBox.transform.TransformPoint(SampleBoxLocal());
            else if (useTrainingStages)
            {
                int stage = CurrentTrainingStage > 0 && Random.value < 0.2f ? Random.Range(0, CurrentTrainingStage) :
                    Mathf.Max(0, CurrentTrainingStage);
                point = startPosition + startRotation * LessonOffset(stage, Random.value, Random.value, Random.value);
            }
            else
            {
                float angle = Random.Range(-targetAngle, targetAngle);
                point = startPosition + startRotation * Quaternion.Euler(0f, angle, 0f) * Vector3.forward *
                    Random.Range(minDistance, maxDistance);
                point.y = startPosition.y + Random.Range(-targetHeight, targetHeight);
            }
            if (!AdjustSpawnPoint(ref point, radius) || !ValidSpawn(point, reference, radius)) continue;
            SpawnRejections = $"bounds/water={rejectBounds}, distance/height={rejectDistance}, body={rejectBody}, obstacles={rejectObstacle}, path={rejectPath}";
            SpawnStatus = targetSpawnBox ? (requestedSpawnBand >= 0 ? "Height band " + requestedSpawnBand : "Full box (uniform rejection sampling)") : "No box: legacy/stage sampling";
            return true;
        }
        SpawnRejections = $"bounds/water={rejectBounds}, distance/height={rejectDistance}, body={rejectBody}, obstacles={rejectObstacle}, path={rejectPath}";
        SpawnStatus = "No valid target in band " + requestedSpawnBand + " after " + LastSpawnAttempts +
            " attempts. No replacement with an easier band. " + SpawnRejections;
        return false;
    }

    /// <summary>Preserves 25 legacy observations; optionally appends relative target velocity (28 total).</summary>
    /// <remarks>Preserve this exact order in training and inference for the same ONNX model.</remarks>
    public override void CollectObservations(VectorSensor sensor)
    {
        Vector3 goal = transform.InverseTransformDirection(GoalPosition - body.position);
        Vector3 velocity = transform.InverseTransformDirection(
            body.linearVelocity);
        // Legacy observation layout: target direction (3), distance (1), velocity (3),
        // yaw rate (1), smoothed command (5), tail (5) and flippers (7) for 25 values.
        // Target direction uses three values.
        sensor.AddObservation(goal.normalized);
        // Target distance uses one value.
        // Keep this scale fixed throughout training.
        sensor.AddObservation(Mathf.Clamp01(goal.magnitude / 60f));
        sensor.AddObservation(
            Vector3.ClampMagnitude(
                velocity / Mathf.Max(0.1f, Motor.maxForwardSpeed),
                2f));                                          // 3
        sensor.AddObservation(
            Mathf.Clamp(body.angularVelocity.y / 2f, -1f, 1f)); // 1
        sensor.AddObservation(Motor.Smooth.x);                  // 1
        sensor.AddObservation(Motor.Smooth.y);                  // 1
        sensor.AddObservation(Motor.Smooth.z);                  // 1
        sensor.AddObservation(Motor.Smooth.w);                  // 1
        sensor.AddObservation(Motor.SmoothFlipper);             // 1
        sensor.AddObservation(Mathf.Sin(Motor.Phase));          // 1
        sensor.AddObservation(Mathf.Cos(Motor.Phase));          // 1
        sensor.AddObservation(Motor.TailStrength);              // 1
        sensor.AddObservation(Motor.TailActive ? 1f : 0f);       // 1
        sensor.AddObservation(Motor.TailCooldown01);            // 1
        sensor.AddObservation(Mathf.Sin(Motor.FlipperPhase));   // 1
        sensor.AddObservation(Mathf.Cos(Motor.FlipperPhase));   // 1
        sensor.AddObservation(Motor.FlipperActive ? 1f : 0f);    // 1
        sensor.AddObservation(Motor.FlipperCooldown01);         // 1
        sensor.AddObservation(Motor.FlipperPair);               // 1
        sensor.AddObservation(Motor.FlipperSteering);           // 1
        sensor.AddObservation(Motor.FlipperVertical);           // 1
        if (observeTargetRelativeVelocity)
            sensor.AddObservation(Vector3.ClampMagnitude(transform.InverseTransformDirection(
                TargetVelocity - body.linearVelocity) / Mathf.Max(0.1f, Motor.maxForwardSpeed), 2f));
    }

    /// <summary>
    /// Converts the five locomotion actions into motor commands (effort, cadence, steering, vertical, paired
    /// flippers), applies action-change costs and forwards extra actions to <see cref="ApplyAdditionalActions"/>.
    /// </summary>
    public override void OnActionReceived(ActionBuffers actions)
    {
        if (TrainingActivityInProgress || (ExternalEvaluation && evaluationRuleControl)) return;
        if (!episodeActive)
        {
            if (evaluationPause && isActiveAndEnabled && Motor && Motor.isActiveAndEnabled)
            {
                Motor.SetCommand(evaluationEffort, 0.04f, evaluationSteering, 0f);
                ApplyAdditionalActions(actions.ContinuousActions, evaluationSteering);
            }
            else if (Motor) Motor.Stop();
            return;
        }
        if (!isActiveAndEnabled || !Motor || !Motor.isActiveAndEnabled) return;
        if (breathingTraining.IsBreathing) { Motor.Stop(); return; }
        var a = actions.ContinuousActions;
        // a[0] is effort, a[1] is cadence and a[2] is steering.
        // a[3] is vertical input and a[4] is two-flipper thrust.
        float effort = Mathf.Clamp01((a[0] + 1f) * 0.5f);
        float cadence = Mathf.Clamp01((a[1] + 1f) * 0.5f);
        float steering = Mathf.Clamp(a[2], -1f, 1f);
        float paired = Mathf.Clamp01((a[4] + 1f) * 0.5f);
        // Action 3 retains its original ascent/descent meaning.
        float vertical = Mathf.Clamp(a[3], -1f, 1f);
        float requestedSteering = steering;
        float ascentFocus = breathingTraining.VerticalFocus(body.position);
        steering *= Mathf.Lerp(1f, 0.14f, ascentFocus);
        effort *= Mathf.Lerp(1f, 0.28f, ascentFocus);
        vertical = Mathf.Clamp(vertical * Mathf.Lerp(1f, 1.25f, ascentFocus), -1f, 1f);
        if (trainingActivities.IsResting)
            trainingActivities.LimitRestCommand(ref effort, ref cadence, ref steering, ref vertical, ref paired);
        Vector4 action = new Vector4(effort, cadence, steering, vertical);
        if (hasLastAction && !ExternalEvaluation)
        {
            float change = (action - lastAction).sqrMagnitude + Mathf.Pow(paired - lastPairedAction, 2f);
            actionVariation += Mathf.Sqrt(change);
            actionSamples++;
            if (Mathf.Sqrt(change) > abruptActionThreshold) abruptActions++;
            if (enableEfficiencyShaping)
            {
                float reversal = trainingActivities.IsResting ? 0f :
                    SteeringReversalStrength(lastSteeringRequest, requestedSteering);
                float penalty = -episodeActionCost * change - episodeReversalCost * reversal;
                efficiencyTotal += penalty;
                AddReward(penalty);
            }
        }
        lastAction = action; lastPairedAction = paired; hasLastAction = true;
        lastSteeringRequest = requestedSteering;
        Motor.SetCommand(effort, cadence, steering, vertical, paired);
        ApplyAdditionalActions(a, steering);
    }

    /// <summary>Cancels running activities and stops the motor.</summary>
    protected override void OnDisable()
    {
        if (Academy.IsInitialized) Academy.Instance.AgentPreStep -= ApplySessionLimits;
        CancelTrainingActivity();
        if (activityBreaks) activityBreaks.EndSession();
        RestoreSessionStepLimit();
        if (episodeActive && !ExternalEvaluation)
        {
            episodeActive = false;
            RecordEpisode(EpisodeResult.Interrupted, 0f);
        }
        episodeActive = false;
        evaluationRuleControl = false;
        breathingTraining.Reset();
        trainingActivities.Reset();
        TargetVelocity = Vector3.zero;
        if (Motor) Motor.Stop();
        base.OnDisable();
    }

    /// <summary>Restores the step limit when the agent is destroyed.</summary>
    void OnDestroy()
    {
        breathingTraining.Dispose();
        trainingActivities.Dispose();
    }

    /// <summary>Labels the target direction (Front/Left/Right/Up/Down/...) for the metrics.</summary>
    void SetTargetSector(Vector3 position, Vector3 origin, Quaternion rotation)
    {
        Vector3 localGoal = Quaternion.Inverse(rotation) * (position - origin);
        targetSector = Mathf.Abs(localGoal.y) >= 1.5f ? (localGoal.y > 0f ? "Up" : "Down") :
            Mathf.Abs(Mathf.Atan2(localGoal.x, localGoal.z) * Mathf.Rad2Deg) >= 40f ?
                (localGoal.x > 0f ? "Right" : "Left") : "Front";
    }

    /// <summary>Resets distance and path tracking for a new goal position.</summary>
    void ResetGoalTracking(Vector3 position)
    {
        previousTargetPosition = position;
        previousDistance = startDistance = closestDistance = Vector3.Distance(body.position, position);
        episodePathOrigin = previousBodyPosition = body.position;
        previousForward = body.rotation * Vector3.forward;
        lastVelocity = body.linearVelocity;
        TargetVelocity = Vector3.zero;
        cumulativeApproachProgress = bestApproachProgress = cumulativeClosing = bestClosing = 0f;
        progressMetres = 0f;
        contactPending = captureLatched = hasLastAction = false;
    }

    /// <summary>Randomly starts a rest or point-of-interest task for this episode.</summary>
    void BeginAdditionalTraining()
    {
        if (infiniteSession || breathEpisode || !float.IsPositiveInfinity(breathAt) ||
            !AllowsOpenWaterTasks || PreviewTask == ActivityPreview.Breathing) return;
        bool previewInterest = PreviewTask == ActivityPreview.FixedInterest;
        if (!AdditionalTrainingEnabled && !previewInterest) return;
        var parameters = Academy.Instance.EnvironmentParameters;
        float duration = MaxStep > 0 ? Mathf.Min(episodeSeconds, MaxStep * Time.fixedDeltaTime) : episodeSeconds;
        float restProbability = !previewInterest && duration > trainingActivities.RestSeconds ?
            Mathf.Clamp01(parameters.GetWithDefault("rest_episode_probability", trainingActivities.RestProbability)) : 0f;
        float interestProbability = duration > trainingActivities.InterestSwitchSeconds ?
            (previewInterest ? 1f :
                Mathf.Clamp01(parameters.GetWithDefault("interest_episode_probability", trainingActivities.InterestProbability))) : 0f;
        if (restProbability <= 0f && interestProbability <= 0f) return;
        float sample = Random.value;
        if (restProbability >= 1f || sample < restProbability)
        {
            trainingActivities.BeginRest(trainingTarget, Motor, false);
            return;
        }
        if (interestProbability <= 0f || sample > restProbability + interestProbability) return;
        for (int attempt = 0; attempt < 32; attempt++)
        {
            Vector3 offset = Random.insideUnitSphere * 8f;
            offset.y *= 0.25f;
            Vector3 point = startPosition + offset;
            if (offset.sqrMagnitude < 9f || (point - trainingTarget.position).sqrMagnitude < 9f ||
                !ValidSpawn(point, startPosition, MLocomotionTrainingActivities.InterestRadius)) continue;
            trainingActivities.BeginInterest(trainingTarget, point);
            return;
        }
    }

    /// <summary>Advances the rest/interest task; returns true when it handled this step.</summary>
    bool UpdateAdditionalTraining(float dt)
    {
        if (trainingActivities.CancelUnavailableInterest())
            BeginTargetLeg(trainingTarget.position);
        else if (trainingActivities.SwitchTargetIfDue(trainingTarget, elapsed))
        {
            IsMovingTarget = false;
            targetMotionVelocity = Vector3.zero;
            BeginTargetLeg(ActiveTarget.position);
        }
        else if (trainingActivities.EndRestIfDue(elapsed))
            ResetGoalTracking(trainingTarget.position);

        if (!trainingActivities.IsResting) return false;
        restSeconds += dt;
        float reward = trainingActivities.RestReward(body.linearVelocity.magnitude, dt);
        AddReward(reward);
        efficiencyTotal += reward;
        TrackMovement(Vector3.Distance(body.position, previousBodyPosition), dt);
        if (elapsed >= episodeSeconds)
            FinishEpisode(EpisodeResult.Timeout, -episodeFailureCost);
        return true;
    }

    /// <summary>Starts a new leg towards a target (infinite sessions and activity hand-overs).</summary>
    void BeginTargetLeg(Vector3 position)
    {
        CurrentHeightBand = HeightBand(position);
        SetTargetSector(position, body.position, body.rotation);
        OnActiveTargetChanged(position);
        ResetGoalTracking(position);
    }

    /// <summary>Accumulates distance, speed and acceleration statistics.</summary>
    void TrackMovement(float distance, float dt)
    {
        travelledMetres += distance;
        float speed = body.linearVelocity.magnitude;
        speedIntegral += speed * dt;
        speedSquaredIntegral += speed * speed * dt;
        peakAcceleration = Mathf.Max(peakAcceleration, (body.linearVelocity - lastVelocity).magnitude / dt);
        lastVelocity = body.linearVelocity;
        previousBodyPosition = body.position;
        peakSpeed = Mathf.Max(peakSpeed, speed);
    }

    /// <summary>Charges sustained high tail effort and cadence.</summary>
    void RewardTailEfficiency(float dt, float forwardProgress)
    {
        if (episodeTailCost <= 0f || Motor.IsBottomWalking) return;
        float effort = Motor.Smooth.x;
        float cadence = Mathf.Max(Motor.Smooth.y, effort * 0.85f);
        swimSeconds += dt;
        effortIntegral += effort * dt;
        cadenceIntegral += cadence * dt;
        if (effort >= 0.9f || cadence >= 0.9f) highEffortSeconds += dt;

        float highEffort = Mathf.InverseLerp(0.55f, 1f, effort);
        float highCadence = Mathf.InverseLerp(0.55f, 1f, cadence);
        float load = (highEffort * highEffort + highCadence * highCadence) * 0.5f;
        float productiveStroke = Mathf.Clamp01(forwardProgress /
            Mathf.Max(0.001f, Motor.maxForwardSpeed * dt * 0.35f));
        float relief = Motor.TailBurstAllowance * (UsesBoundedProgress ? productiveStroke : 1f);
        float cost = -episodeTailCost * dt * load * Mathf.Lerp(1f, 0.25f, relief);
        efficiencyTotal += cost;
        AddReward(cost);
    }

    /// <summary>Configures a breathing episode: delay, ascent column and rewards.</summary>
    void BeginBreathEpisode()
    {
        MBreathVisual breath = Motor.BreathVisual;
        if (!AllowsOpenWaterTasks || PreviewTask == ActivityPreview.FixedInterest || !breath || !breath.WaterSurface) return;
        BoxCollider lower = breathingTraining.ResolveSurface(breath);
        if (Academy.Instance.IsCommunicatorOn)
            Academy.Instance.StatsRecorder.Add("Breathing/SurfaceConfigured", lower ? 1f : 0f);
        if (!lower) return;
        var parameters = Academy.Instance.EnvironmentParameters;
        float probability = PreviewTask == ActivityPreview.Breathing ? 1f :
            Mathf.Clamp01(parameters.GetWithDefault("breath_episode_probability", breathingTraining.EpisodeProbability));
        if (breathLesson == 1) probability = 1f;
        if (breathLesson == 2) probability = Mathf.Max(0.6f, probability);
        if (probability <= 0f || (probability < 1f && Random.value >= probability)) return;
        if (IsActivityPreview || breathLesson != 0)
        {
            breathAt = 0f;
            TryStartScheduledBreath();
            return;
        }
        float minDelay = Mathf.Max(0.1f, parameters.GetWithDefault("breath_delay_min_seconds", 3f));
        float maxDelay = Mathf.Max(minDelay, parameters.GetWithDefault("breath_delay_max_seconds", 8f));
        breathAt = Random.Range(minDelay, maxDelay);
    }

    /// <summary>Starts the scheduled breath once its delay has elapsed.</summary>
    bool TryStartScheduledBreath()
    {
        if (float.IsPositiveInfinity(breathAt)) return false;
        breathAt = float.PositiveInfinity;
        MBreathVisual breath = Motor.BreathVisual;
        BoxCollider lower = breathingTraining.ResolveSurface(breath);
        bool placed = lower && breathingTraining.Prepare(lower, breath.WaterSurface, trainingTarget,
            bodyCollider, body, body.position, body.rotation, targetSpawnBox, breathLesson, ClearSpawnPath,
            nearSwimmer: breathLesson == 0 || episodeBreathColumnRadius > 0f,
            columnRadius: episodeBreathColumnRadius);
        if (Academy.Instance.IsCommunicatorOn)
            Academy.Instance.StatsRecorder.Add("Breathing/Placement", placed ? 1f : 0f);
        if (!placed) return false;

        breathEpisode = true;
        Vector3 approach = breathingTraining.ApproachPosition;
        breathStartDistance = previousBreathDistance = Vector3.Distance(body.position, approach);
        breathProgressMetres = 0f;
        bestBreathHeightError = Mathf.Abs(approach.y - body.position.y);
        TargetVelocity = Vector3.zero;
        previousBodyPosition = body.position;
        previousForward = body.rotation * Vector3.forward;
        lastVelocity = body.linearVelocity;
        hasLastAction = false;
        OnActiveTargetChanged(approach);
        return true;
    }

    /// <summary>Rewards the ascent to the surface, completes the breath and hands back to the target.</summary>
    void UpdateBreathEpisode(float dt)
    {
        breathingSeconds += dt;
        if (breathingTraining.IsSeeking)
        {
            Vector3 offset = breathingTraining.ApproachPosition - body.position;
            float distance = offset.magnitude;
            float advance = previousBreathDistance - distance;
            RewardTailEfficiency(dt, advance);
            float progress = episodeBreathBudget > 0f ?
                BoundedProgressReward(advance, breathStartDistance, episodeBreathBudget, ref breathProgressMetres) :
                advance * Mathf.Max(0f, approachRewardPerMetre);
            float heightError = Mathf.Abs(offset.y);
            float ascent = Mathf.Max(0f, bestBreathHeightError - heightError);
            bestBreathHeightError = Mathf.Min(bestBreathHeightError, heightError);
            float previousHeightReward = Mathf.Min(episodeBreathAscentCap, breathAscentMetres * episodeAscentReward);
            breathAscentMetres += ascent;
            float heightReward = Mathf.Min(episodeBreathAscentCap, breathAscentMetres * episodeAscentReward) - previousHeightReward;
            float heightDelay = Mathf.Clamp(offset.y, 0f, 2f) * Mathf.Max(0f, heightDelayPenalty);
            if (episodeBreathBudget > 0f) heightDelay *= 0.25f;
            float timeReward = -(episodeTimeCost + heightDelay) * dt;
            AddReward(progress + heightReward + timeReward);
            approachTotal += progress;
            heightTotal += heightReward;
            timeTotal += timeReward;
            previousBreathDistance = distance;
            RewardTurnEfficiency(breathingTraining.PolicyPosition(previousBodyPosition), ascending: true);
            float lateralTravel = Vector3.ProjectOnPlane(body.position - previousBodyPosition, Vector3.up).magnitude;
            Vector3 previousOffset = breathingTraining.ApproachPosition - previousBodyPosition;
            float usefulLateral = Mathf.Max(0f, Vector3.ProjectOnPlane(previousOffset, Vector3.up).magnitude -
                Vector3.ProjectOnPlane(offset, Vector3.up).magnitude);
            float sidewaysCost = -episodeBreathLateralCost * Mathf.Max(0f, lateralTravel - usefulLateral);
            AddReward(sidewaysCost);
            efficiencyTotal += sidewaysCost;
            breathHorizontalMetres += lateralTravel;
            previousForward = body.rotation * Vector3.forward;
            TrackMovement(Vector3.Distance(body.position, previousBodyPosition), dt);
            MBreathVisual breath = Motor.BreathVisual;
            if (breath && breathingTraining.AtLowerSurface(body, bodyCollider) && breath.TryStartFloating())
            {
                reachedBreathSurface = true;
                float bonus = Mathf.Max(0f, breathingTraining.WaypointReward);
                AddReward(bonus);
                approachTotal += bonus;
                Motor.Stop();
                breathingTraining.BeginFloating(breath);
            }
            else if (distance > EffectiveFailureDistance())
            {
                FinishEpisode(EpisodeResult.TooFar, -episodeFailureCost);
                return;
            }
        }
        else if (!breathingTraining.CycleRunning)
        {
            if (!breathingTraining.CycleCompleted)
            {
                FinishEpisode(EpisodeResult.Timeout, -episodeFailureCost);
                return;
            }
            breathedThisEpisode = true;
            AddReward(episodeBreathCompletion);
            approachTotal += episodeBreathCompletion;
            breathingTraining.Reset();
            BeginTargetLeg(trainingTarget.position);
            RequestDecision();
            return;
        }
        if (!infiniteSession && breathingSeconds >= episodeBreathTimeout)
            FinishEpisode(EpisodeResult.Timeout, -episodeFailureCost);
    }

    /// <summary>
    /// Per-physics-step episode logic: moves the target, updates activities and breathing, applies progress, time
    /// and efficiency rewards, and ends the episode on capture, timeout or distance failure.
    /// </summary>
    protected void FixedUpdate()
    {
        ApplySessionLimits(0);
        if (ExternalEvaluation) return;
        if (TrainingActivityInProgress)
        {
            if (activityBreaks && activityBreaks.Tick(Time.time)) return;
            TrainingActivityInProgress = false;
            // Preserve the full step budget for the next target.
            if (maxStepBeforeActivity > 0)
                MaxStep = (int)System.Math.Min(int.MaxValue, (long)StepCount + maxStepBeforeActivity);
            maxStepBeforeActivity = 0;
            if (HasFoodTrainingTarget)
            {
                if (activityBreaks.FoodAnimationCompleted)
                    FinishEpisode(EpisodeResult.Captured, episodeFoodCaptureReward);
                else
                {
                    // Momentum can carry the lettuce beyond the flippers' reach.
                    // Allow the policy to retry the approach to the same target.
                    RequestDecision();
                }
                return;
            }
            ResetEpisodeState();
            BeginTargetEpisode();
            if (episodeActive) RequestDecision();
            return;
        }
        if (!ready || !episodeActive || !trainingTarget || !Motor || !Motor.isActiveAndEnabled) return;
        float dt = Time.fixedDeltaTime;
        elapsed += dt;
        if (elapsed >= breathAt && TryStartScheduledBreath()) return;
        if (breathingTraining.IsPending)
        {
            UpdateBreathEpisode(dt);
            return;
        }
        if (UpdateAdditionalTraining(dt)) return;
        Transform goal = ActiveTarget;
        bool foodGoal = HasFoodTrainingTarget;
        // Credit only the animal's progress toward the previous target position;
        // a target moving toward a stationary animal must not earn progress reward.
        float distanceBeforeTargetMove = Vector3.Distance(body.position, previousTargetPosition);
        float animalProgress = previousDistance - distanceBeforeTargetMove;
        RewardTailEfficiency(dt, animalProgress);
        float progress = UsesBoundedProgress ?
            BoundedProgressReward(animalProgress, startDistance, episodeProgressBudget, ref progressMetres) :
            animalProgress * Mathf.Max(0f, approachRewardPerMetre);
        AddReward(progress);
        approachTotal += progress;
        if (foodGoal)
        {
            float docking = activityBreaks.FoodDockQuality(body);
            float dockReward = episodeDockBudget * (docking - previousDockQuality);
            AddReward(dockReward);
            approachTotal += dockReward;
            previousDockQuality = docking;
        }
        RewardTurnEfficiency(previousTargetPosition, ascending: false);
        RewardCoordinatedApproach(dt);
        RewardAdditionalProgress();
        RewardStraightPath(dt);
        float stepTravel = Vector3.Distance(body.position, previousBodyPosition);
        if (enableEfficiencyShaping)
        {
            float cost = -Mathf.Max(0f, stepTravel - animalProgress) * episodeTravelCost;
            efficiencyTotal += cost; AddReward(cost);
        }
        TrackMovement(stepTravel, dt);
        // Test before AND after target movement so a contact cannot escape by moving away.
        bool captured = !foodGoal && TouchingTarget(Vector3.Distance(body.position, goal.position));
        MoveTarget(dt);
        Vector3 currentGoal = foodGoal ? activityBreaks.FoodGoal : goal.position;
        float distance = Vector3.Distance(body.position, currentGoal);
        if (enableEfficiencyShaping && IsMovingTarget)
        {
            float fresh = NewApproachProgress(previousDistance - distance, ref cumulativeClosing, ref bestClosing);
            float pursuitWeight = UsesBoundedProgress ? Mathf.Min(1f, 8f / Mathf.Max(1f, startDistance)) : 1f;
            float reward = Mathf.Min(fresh, Mathf.Max(0f, animalProgress)) * pursuitProgressRewardPerMetre * pursuitWeight;
            efficiencyTotal += reward; AddReward(reward);
        }
        float timeReward = -episodeTimeCost * dt *
            (enableEfficiencyShaping && IsMovingTarget ? episodeMovingTimeMultiplier : 1f);
        AddReward(timeReward);
        timeTotal += timeReward;
        previousDistance = distance;
        previousTargetPosition = currentGoal;
        closestDistance = Mathf.Min(closestDistance, Mathf.Min(distanceBeforeTargetMove, distance));
        if (foodGoal)
        {
            if (activityBreaks.TryBeginEating(Time.time))
                BeginTrainingAnimation();
            else if (elapsed >= TargetEpisodeSeconds)
                FinishEpisode(EpisodeResult.Timeout, -episodeFailureCost);
            return;
        }
        bool touching = captured || TouchingTarget(distance);
        contactPending = false;
        touching &= AllowsCapture;
        if (touching && trainingActivities.AwaitingInterest)
        {
            float bonus = trainingActivities.InitialTargetReward;
            AddReward(bonus);
            sessionCaptureReward += bonus;
            trainingActivities.BeginRest(trainingTarget, Motor, true);
            TargetVelocity = Vector3.zero;
            hasLastAction = false;
            return;
        }
        if (!infiniteSession && touching)
        {
            if (TryStartScheduledBreath()) return;
            FinishEpisode(EpisodeResult.Captured, Mathf.Max(0f, captureReward));
            return;
        }
        if (infiniteSession)
        {
            if (touching && !captureLatched)
            {
                captureLatched = true;
                float bonus = Mathf.Max(0f, captureReward);
                AddReward(bonus);
                // Keep the reward breakdown balanced when the session later ends.
                sessionCaptureReward += bonus;
                NotifyTargetReached(goal);
            }
            // Require a contact-free step before rearming, including after respawn.
            distance = Vector3.Distance(body.position, goal.position);
            if (!touching && !OverlappingTarget(distance)) captureLatched = false;
        }
        if (!trainingActivities.AwaitingInterest && distance > EffectiveFailureDistance())
            FinishEpisode(EpisodeResult.TooFar, -episodeFailureCost);
        else if (!infiniteSession && elapsed - breathingSeconds >= episodeSeconds)
            FinishEpisode(EpisodeResult.Timeout, -episodeFailureCost);
    }

    /// <summary>Stops any running training activity and returns the motor to the policy.</summary>
    void CancelTrainingActivity()
    {
        if (activityBreaks) activityBreaks.Cancel();
        TrainingActivityInProgress = false;
        if (maxStepBeforeActivity > 0)
        {
            MaxStep = maxStepBeforeActivity;
            maxStepBeforeActivity = 0;
        }
    }

    /// <summary>Simple steering controller towards the goal, used for manual testing without a model.</summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        Vector3 goal = transform.InverseTransformDirection(GoalPosition - body.position);
        float horizontalDistance = new Vector2(goal.x, goal.z).magnitude;
        float angle = Mathf.Atan2(goal.x, goal.z) * Mathf.Rad2Deg;
        float effort = Mathf.Clamp01(horizontalDistance - successRadius);
        if (IsMovingTarget && !breathingTraining.IsPending && !trainingActivities.IsResting)
        {
            // Deterministic heuristic only. PPO still owns all five actions and
            // must learn pursuit; never overwrite policy output with a hidden boost.
            float pursuit = movingTargetSpeed / Mathf.Max(0.1f, Motor.maxForwardSpeed);
            effort = Mathf.Max(effort, Mathf.Clamp01(pursuit * 1.25f + horizontalDistance * 0.15f));
        }
        if (Mathf.Abs(angle) > 70f)
            effort *= 0.2f;
        // Steer toward the target height and reduce the vertical command
        // when the body already has velocity in that direction.
        float vertical = Mathf.Clamp(
            goal.y * 1.5f - (body.linearVelocity.y - TargetVelocity.y) * 2f,
            -1f, 1f);
        var a = actionsOut.ContinuousActions;
        a[0] = effort * 2f - 1f;
        a[1] = effort * 2f - 1f;
        a[2] = Mathf.Clamp(angle / 45f, -1f, 1f);
        a[3] = vertical;
        a[4] = -1f;
    }
    /// <summary>Vector observation size of the base locomotion block (25, or 28 with relative target velocity).</summary>
    public virtual int ObservationCount => observeTargetRelativeVelocity ? 28 : 25;

    /// <summary>Subclass hook called at the end of <see cref="Initialize"/>.</summary>
    protected virtual void ConfigureAgent() { }
    /// <summary>Subclass hook: return false to force a static target this episode.</summary>
    protected virtual bool AllowsMovingTarget() => true;
    /// <summary>Subclass hook: return false to disable breathing, rest and interest tasks this episode.</summary>
    protected virtual bool AllowsOpenWaterTasks => true;
    /// <summary>Subclass hook called after a new target is placed.</summary>
    protected virtual void OnTargetSpawned(Vector3 destination) { }
    /// <summary>Subclass hook called when the active goal changes mid-episode.</summary>
    protected virtual void OnActiveTargetChanged(Vector3 destination) { }
    /// <summary>Subclass hook called at the start of each episode.</summary>
    protected virtual void OnEpisodeStarted() { }
    /// <summary>Subclass hook called once before a batch of spawn samples.</summary>
    protected virtual void PrepareSpawnSampling() { }
    /// <summary>Subclass hook that may move or reject a spawn sample.</summary>
    protected virtual bool AdjustSpawnPoint(ref Vector3 point, float radius) => true;
    /// <summary>Subclass hook that receives the action buffer after the locomotion actions are applied.</summary>
    protected virtual void ApplyAdditionalActions(ActionSegment<float> actions, float steering) { }
    /// <summary>Subclass hook for extra progress rewards each physics step.</summary>
    protected virtual void RewardAdditionalProgress() { }
    /// <summary>Subclass hook: return false to ignore target contact for now.</summary>
    protected virtual bool AllowsCapture => true;
}
