using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Controller of the VR experiment (scene 03). The trained policy keeps swimming towards a goal that this
/// script moves around; between pursuits the manatee responds to the visitor, follows and eats offered lettuce,
/// grazes on plots the visitor has sown, rests and surfaces to breathe every 40-60 s.
/// </summary>
/// <remarks>
/// The policy is used in evaluation mode (<see cref="ManateeLocomotionAgentBase.ConfigureEvaluation"/>).
/// Short "local control" phases (settling on grass, biting, breathing) give the motor to rules and then give it
/// back to the policy. Gaze is driven by <see cref="MHeadGazeController.SetExternalFocus"/> for natural glances.
/// </remarks>
[DefaultExecutionOrder(-250)]
public sealed class MVRManateeExperiment : MonoBehaviour
{
    /// <summary>Behaviour phase of the manatee in the experiment.</summary>
    internal enum Phase
    {
        Pursuit, Rest, SeekingAir, Breathing, ApproachingOffer, SeekingLettuce, Eating,
        SeekingGrass, SettlingGrass, Grazing, WaitingForGrass
    }

    /// <summary>The visitor's XR rig (its camera is the visitor's head).</summary>
    [SerializeField] XROrigin xrOrigin;
    /// <summary>The manatee agent running the trained policy.</summary>
    [SerializeField] MObstacleAvoidanceAgent swimmer;
    /// <summary>Activity state machine (rest and breathing animations).</summary>
    [SerializeField] MManateeActivities activities;
    /// <summary>Invisible patrol goal followed between interactions.</summary>
    [SerializeField] SmoothWanderingTarget wanderingTarget;
    /// <summary>Breathing trigger just below the water surface.</summary>
    [SerializeField] BoxCollider lowerSurface;
    /// <summary>Goal transform reused for approaches (visitor, food, grass).</summary>
    [SerializeField] Transform visitGoal;
    /// <summary>Visible marker used as the breathing goal.</summary>
    [SerializeField] MVisualInterest respirationMarker;
    /// <summary>Water surface renderer that receives the breathing ripples.</summary>
    [SerializeField] Renderer water;
    /// <summary>Scene points the manatee may glance at while swimming.</summary>
    [SerializeField] MVisualInterest[] points;
    /// <summary>Lettuces in the basket.</summary>
    [SerializeField] MVRLettuce[] lettuces;
    /// <summary>Planting plots.</summary>
    [SerializeField] MVRSeedPlot[] plots;
    /// <summary>Random interval between breaths, in seconds.</summary>
    [SerializeField] Vector2 breathIntervalSeconds = new Vector2(40f, 60f);
    /// <summary>Random duration of a patrol pursuit, in seconds.</summary>
    [SerializeField] Vector2 pursuitInterval = new Vector2(23f, 34f);
    /// <summary>Random rest duration, in seconds.</summary>
    [SerializeField] Vector2 restInterval = new Vector2(15f, 20f);
    /// <summary>Gaze offsets in metres relative to the snout during rest.</summary>
    [Tooltip("Gaze offsets in metres relative to the snout during rest.")]
    [SerializeField] Vector3[] restLookPoints =
    {
        new Vector3(-0.16f, 0.04f, 2f),
        new Vector3(0.19f, -0.04f, 2f),
        new Vector3(0.05f, 0.06f, 2f)
    };

    /// <summary>Breathing planner shared with training (waypoint under the surface).</summary>
    readonly MBreathTrainingTask breathing = new MBreathTrainingTask();
    /// <summary>Water shader property that receives the ripple origin.</summary>
    static readonly int RippleOrigin = Shader.PropertyToID("_RippleOrigin");
    /// <summary>Distance at which the policy hands grass approach over to local control.</summary>
    const float GrassApproachReach = 0.7f;
    /// <summary>Distance from the snout at which a clump can be bitten.</summary>
    const float GrassBiteReach = 0.24f;

    MSwimMotor motor;
    Rigidbody body;
    Collider hull;
    Transform eyes;
    MBreathVisual breath;
    MLettuceFeeding feeding;
    MBottomGrazing grazing;
    MGrazingVisual grazingVisual;
    MaterialPropertyBlock waterProperties;
    MVRLettuce food;
    MVRSeedPlot meadow;
    Phase phase;
    float breathAt, phaseUntil, nextGlance, glanceUntil, nextVisitorResponse;
    float assistAt;
    float settledSince, lastBiteAt;
    bool repositioningGrass;
    float nextRestGlance, restGlanceUntil;
    int restPointIndex = -1;
    Vector2 restLook, restLookGoal, restLookVelocity;
    float nextWalkGlance, walkGlanceUntil, walkLookWeight;
    int walkGlanceSide = -1;
    Vector3 walkLookPoint;
    Vector2 walkLook, walkLookVelocity;
    Vector3 previousEyes;
    float visitorMotion;
    bool ready;

    /// <summary>Current phase.</summary>
    internal Phase CurrentPhase => phase;
    /// <summary>Minutes until the next scheduled breath.</summary>
    public float MinutesUntilBreath => Mathf.Max(0f, breathAt - Time.time) / 60f;

    /// <summary>Validates references, puts the agent in evaluation mode and caches components.</summary>
    void Awake()
    {
        if (!xrOrigin || !xrOrigin.Camera || !swimmer || !swimmer.gaze || !swimmer.gaze.vision || !activities ||
            !wanderingTarget || !lowerSurface || !visitGoal || !respirationMarker || !water)
        {
            Debug.LogError("Assign the required VR experiment references.", this);
            enabled = false;
            return;
        }

        eyes = xrOrigin.Camera.transform;
        motor = swimmer.Motor;
        body = motor.Body;
        hull = body.GetComponent<Collider>();
        feeding = swimmer.GetComponent<MLettuceFeeding>();
        grazing = swimmer.GetComponent<MBottomGrazing>();
        grazingVisual = swimmer.GetComponentInChildren<MGrazingVisual>();
        if (!grazingVisual)
        {
            Debug.LogError("Assign the manatee grazing visual controller.", this);
            enabled = false;
            return;
        }
        var auditory = swimmer.GetComponent<MAuditoryAttentionController>();
        swimmer.auditory = auditory;
        swimmer.gaze.auditory = auditory;
        swimmer.ConfigureEvaluation(wanderingTarget.transform);
        breathing.UseSceneMarker(respirationMarker);
        waterProperties = new MaterialPropertyBlock();
    }

    /// <summary>Configures lettuce physics and schedules the first breath.</summary>
    void Start()
    {
        breath = motor.BreathVisual;
        activities.Initialize(breath.WaterSurface, swimmer.spawnObstacleLayers, Time.time);
        foreach (var serving in lettuces) serving.ConfigureWater(breath.WaterSurface, hull);
        previousEyes = eyes.position;
        ScheduleBreath(Time.time);
        ResumePursuit(Time.time);
        ready = true;
    }

    /// <summary>Resumes the patrol when re-enabled.</summary>
    void OnEnable()
    {
        if (!grazingVisual) return;
        grazingVisual.CanBiteAt = CanBiteGrass;
        grazingVisual.BitGrass += OnGrassBite;
        if (!ready) return;
        previousEyes = eyes.position;
        ScheduleBreath(Time.time);
        ResumePursuit(Time.time);
    }

    /// <summary>Stops activities, releases the gaze and the agent.</summary>
    void OnDisable()
    {
        if (grazingVisual)
        {
            grazingVisual.CanBiteAt = null;
            grazingVisual.BitGrass -= OnGrassBite;
        }
        if (!ready) return;
        grazing.SetGrazingArea(false);
        if (food && food.Current == MVRLettuce.State.InFlippers)
        {
            if (feeding.Consumed) food.MarkSpent(Time.time);
            else food.ResumeFloating();
        }
        breathing.Reset();
        if (breath.IsRunning) breath.ResetBreath();
        activities.SetRestLook(Vector2.zero);
        activities.Cancel();
        swimmer.gaze.SetExternalFocus(null);
        swimmer.gaze.rig.SetWalkLook(Vector2.zero, 0f);
        walkLook = walkLookVelocity = Vector2.zero;
        nextWalkGlance = walkGlanceUntil = walkLookWeight = 0f;
        swimmer.SetEvaluationRuleControl(false);
        swimmer.SetEvaluationRunning(false);
    }

    /// <summary>Random value inside an interval.</summary>
    static float Sample(Vector2 interval) => Random.Range(interval.x, Mathf.Max(interval.x, interval.y));

    /// <summary>Schedules the next breath.</summary>
    void ScheduleBreath(float now) => breathAt = now + Sample(breathIntervalSeconds);

    /// <summary>Context menu: breathe now (testing without controllers).</summary>
    [ContextMenu("Test breathing now")]
    void PreviewBreath()
    {
        if (Application.isPlaying) breathAt = Time.time;
    }

    /// <summary>Assigns the policy's movement target and the optional independent gaze target.</summary>
    void SetGoal(Transform target, Transform lookAt = null)
    {
        swimmer.SetEvaluationRuleControl(false);
        swimmer.ConfigureEvaluation(target);
        swimmer.SetEvaluationRunning(true);
        swimmer.gaze.SetExternalFocus(lookAt);
    }

    /// <summary>Returns to the patrol goal under policy control.</summary>
    void ResumePursuit(float now, Transform lookAt = null)
    {
        activities.Cancel(blendRest: true);
        grazing.SetGrazingArea(true);
        food = null;
        meadow = null;
        phase = Phase.Pursuit;
        phaseUntil = now + Sample(pursuitInterval);
        nextGlance = now + 1f;
        glanceUntil = lookAt ? now + 2.2f : now;
        wanderingTarget.gameObject.SetActive(true);
        SetGoal(wanderingTarget.transform, lookAt);
    }

    /// <summary>Main state machine: chooses and advances the current phase every physics step.</summary>
    void FixedUpdate()
    {
        float now = Time.time;
        foreach (var serving in lettuces) serving.Refresh(now);
        visitorMotion = Mathf.MoveTowards(visitorMotion, 0f, Time.fixedDeltaTime * 0.42f) +
            Mathf.Min(0.15f, Vector3.Distance(eyes.position, previousEyes));
        previousEyes = eyes.position;
        UpdateRestLook(now);
        UpdateWalkLook(now);

        if (phase is Phase.Pursuit or Phase.Rest or Phase.ApproachingOffer or Phase.SeekingLettuce)
        {
            if (TryAttendToFood(now)) return;
            if (phase == Phase.Pursuit && now >= breathAt && TrySeekAir(now)) return;
        }

        switch (phase)
        {
            case Phase.Pursuit:
                swimmer.SetExternalTargetVelocity(wanderingTarget.Velocity);
                UpdateGlance(now);
                if (TrySeekGrass(now)) break;
                if (now >= phaseUntil && activities.BeginRest(now + Sample(restInterval)))
                {
                    phase = Phase.Rest;
                    nextRestGlance = now + 2.3f;
                    restGlanceUntil = now;
                    wanderingTarget.gameObject.SetActive(false);
                    swimmer.gaze.SetExternalFocus(null);
                    swimmer.SetEvaluationRuleControl(true);
                }
                break;
            case Phase.Rest:
                if ((now >= nextVisitorResponse && visitorMotion > 0.13f && VisitorVisible()) ||
                    !activities.Tick(now))
                {
                    nextVisitorResponse = now + 12f;
                    ResumePursuit(now, VisitorVisible() ? eyes : null);
                }
                else TrySeekGrass(now);
                break;
            case Phase.ApproachingOffer:
                FollowOffer();
                break;
            case Phase.SeekingLettuce:
                FollowLettuce(now);
                break;
            case Phase.Eating:
                if (activities.Tick(now)) break;
                if (feeding.Consumed)
                {
                    food.MarkSpent(now);
                    FinishForaging(now);
                }
                else
                {
                    food.ResumeFloating();
                    BeginLettucePursuit(food, now);
                }
                break;
            case Phase.SeekingGrass:
                FollowGrass(now);
                break;
            case Phase.SettlingGrass:
                SettleForGrass(now);
                break;
            case Phase.Grazing:
                Graze(now);
                break;
            case Phase.WaitingForGrass:
                swimmer.SetExternalTargetVelocity(wanderingTarget.Velocity);
                if (now >= phaseUntil) ContinueGrass(now);
                break;
            case Phase.SeekingAir:
                if (breathing.AtLowerSurface(body, hull) && breath.TryStartFloating()) BeginBreathing(now);
                else if (now >= phaseUntil)
                {
                    Vector3 above = new Vector3(body.position.x, breath.WaterSurface.position.y, body.position.z);
                    if (ClearRoute(body.position, above, Mathf.Min(hull.bounds.extents.x, hull.bounds.extents.z)))
                    {
                        breath.StartBreath();
                        if (breath.IsRunning) { BeginBreathing(now); break; }
                    }
                    breathing.Reset();
                    breathAt = now + 3f;
                    ResumePursuit(now);
                }
                else if (now >= assistAt) SwimToward(visitGoal.position, 0.4f);
                break;
            case Phase.Breathing:
                if (breath.IsRunning) UpdateRipples(now);
                else
                {
                    breathing.Reset();
                    ScheduleBreath(now);
                    ResumePursuit(now);
                }
                break;
        }
    }

    /// <summary>Updates rest/walk gaze and the water ripples.</summary>
    void LateUpdate()
    {
        if (!ready) return;
        Vector3 position = eyes.position;
        float ceiling = breath.WaterSurface.position.y - 0.48f;
        if (position.y > ceiling)
            xrOrigin.transform.position += Vector3.down * (position.y - ceiling);
    }

    /// <summary>Starts following a lettuce or approaching a planted plot when one is available.</summary>
    bool TryAttendToFood(float now)
    {
        MVRLettuce offered = null;
        MVRLettuce released = null;
        foreach (var serving in lettuces)
        {
            if (serving.IsAvailableToEat && (!released || serving.ChangedAt > released.ChangedAt)) released = serving;
            if (serving.Current == MVRLettuce.State.Held && (!offered || serving.ChangedAt > offered.ChangedAt)) offered = serving;
        }

        // Finish approaching a thrown leaf when a participant picks up another one.
        if (released)
        {
            if (phase == Phase.SeekingLettuce && food && food.IsAvailableToEat) return false;
            return BeginLettucePursuit(released, now);
        }

        if (offered)
        {
            if (phase == Phase.ApproachingOffer && food == offered) return false;
            Vector3 eye = swimmer.gaze.vision.eyes.position;
            if ((offered.transform.position - eye).sqrMagnitude < 64f &&
                ClearRoute(eye, offered.transform.position, 0.04f))
            {
                activities.Cancel(blendRest: true);
                phase = Phase.ApproachingOffer;
                food = offered;
                wanderingTarget.gameObject.SetActive(false);
                visitGoal.position = OfferGoal();
                SetGoal(visitGoal, food.transform);
                return true;
            }
        }

        if (phase is Phase.ApproachingOffer or Phase.SeekingLettuce)
        {
            FinishForaging(now);
            return true;
        }
        return false;
    }

    /// <summary>Makes a released (or offered) lettuce the goal.</summary>
    bool BeginLettucePursuit(MVRLettuce serving, float now)
    {
        activities.Cancel(blendRest: true);
        if (!feeding.UseServing(serving.transform)) return false;
        food = serving;
        phase = Phase.SeekingLettuce;
        assistAt = now + 4f;
        wanderingTarget.gameObject.SetActive(false);
        visitGoal.position = LettuceGoal();
        SetGoal(visitGoal, food.transform);
        return true;
    }

    /// <summary>Position in front of the visitor's hand where the manatee waits for an offer.</summary>
    Vector3 OfferGoal()
    {
        Vector3 offer = food.transform.position;
        Vector3 towards = Vector3.ProjectOnPlane(offer - body.position, Vector3.up);
        float distance = Mathf.Max(0f, towards.magnitude - feeding.GrabDistance - 0.55f);
        Vector3 goal = body.position + towards.normalized * distance;
        goal.y = Mathf.Min(offer.y - feeding.GrabHeightOffset, lowerSurface.bounds.min.y - 0.45f);
        return AboveFloor(goal);
    }

    /// <summary>Keeps the goal at the offer position while the visitor holds the lettuce.</summary>
    void FollowOffer()
    {
        visitGoal.position = OfferGoal();
        swimmer.SetExternalTargetVelocity(food.Velocity);
        SwimToward(visitGoal.position, 0.62f, food.transform.position, stopAtGoal: true);
        swimmer.gaze.Apply(0f, 0f);
    }

    /// <summary>Body position from which the lettuce can be grabbed.</summary>
    Vector3 LettuceGoal()
    {
        Vector3 bearing = Vector3.ProjectOnPlane(food.transform.position - body.position, Vector3.up);
        Vector3 heading = bearing.sqrMagnitude > 0.04f ? bearing.normalized : swimmer.transform.forward;
        Vector3 goal = food.transform.position - heading * feeding.GrabDistance - Vector3.up * feeding.GrabHeightOffset;
        return AboveFloor(goal);
    }

    /// <summary>Raises a goal so the body stays above the floor.</summary>
    Vector3 AboveFloor(Vector3 goal)
    {
        if (activities.TryFindFloor(goal + Vector3.up, 4f, out RaycastHit support))
            goal.y = Mathf.Max(goal.y, support.point.y + activities.BodyHeight + 0.03f);
        return goal;
    }

    /// <summary>Ends a food activity and resumes the patrol.</summary>
    void FinishForaging(float now)
    {
        ResumePursuit(now);
        if (now >= breathAt) TrySeekAir(now);
    }

    /// <summary>Tracks a floating lettuce and starts eating when it is in reach.</summary>
    void FollowLettuce(float now)
    {
        visitGoal.position = LettuceGoal();
        swimmer.SetExternalTargetVelocity(food.Velocity);
        if (activities.TryEatAfterSwimming(false, now) ||
            (body.linearVelocity.magnitude < 0.8f && activities.TryEatAfterSwimming(false, now, 0.32f)))
        {
            food.TakeInFlippers();
            phase = Phase.Eating;
            swimmer.SetEvaluationRuleControl(true);
            swimmer.gaze.SetExternalFocus(null);
            return;
        }

        if (now >= assistAt)
            SwimToward(visitGoal.position, 0.64f, food.transform.position);
    }

    /// <summary>Chooses a planted plot to graze on.</summary>
    bool TrySeekGrass(float now, bool continuing = false)
    {
        Vector3 eye = swimmer.gaze.vision.eyes.position;
        MVRSeedPlot best = null;
        float distance = continuing ? float.PositiveInfinity : 49f;
        foreach (var plot in plots)
        {
            if (!plot.CanVisit(now)) continue;
            Vector3 offset = plot.Interest.Position - eye;
            if (offset.sqrMagnitude >= distance ||
                (!continuing && !ClearRoute(eye, plot.Interest.Position, 0.04f))) continue;
            best = plot;
            distance = offset.sqrMagnitude;
        }

        if (!best) return false;
        activities.Cancel(blendRest: true);
        ApproachMeadow(best, now, now + 40f, 3f);
        return true;
    }

    /// <summary>Starts a policy-controlled approach to a planted plot before local grazing control takes over.</summary>
    void ApproachMeadow(MVRSeedPlot plot, float now, float deadline, float policySeconds, bool reposition = false)
    {
        meadow = plot;
        repositioningGrass = reposition;
        grazing.SetGrazingArea(true);
        Vector3 snout = reposition ? grazingVisual.SnoutPosition : grazing.SnoutProbe(motor);
        Vector3 clump = meadow.NearestGrowth(snout);
        Vector3 heading = Vector3.ProjectOnPlane(clump - body.position, Vector3.up).normalized;
        float reach = Vector3.ProjectOnPlane(snout - body.position, Vector3.up).magnitude;
        visitGoal.position = clump - heading * reach * 0.85f +
            Vector3.up * Mathf.Max(0.16f, activities.BodyHeight - 0.025f);
        phase = Phase.SeekingGrass;
        assistAt = now + policySeconds;
        phaseUntil = deadline;
        wanderingTarget.gameObject.SetActive(false);
        SetGoal(visitGoal, meadow.Interest.transform);
    }

    /// <summary>Policy approach to the plot, then hand-over to local control.</summary>
    void FollowGrass(float now)
    {
        if (!meadow.IsReady || now >= phaseUntil)
        {
            meadow.Visited(now);
            ContinueGrass(now);
            return;
        }
        Vector3 offset = Vector3.ProjectOnPlane(visitGoal.position - body.position, Vector3.up);
        if (AtGrass() && (!repositioningGrass || offset.sqrMagnitude <= 0.10f))
        {
            phase = Phase.SettlingGrass;
            settledSince = now;
            swimmer.SetEvaluationRuleControl(true);
            HoldAtGrass();
            return;
        }
        if (now >= assistAt)
        {
            Vector3 goal = visitGoal.position;
            float horizontal = Vector3.ProjectOnPlane(goal - body.position, Vector3.up).magnitude;
            if (motor.IsGrounded && horizontal < 1.65f)
                goal.y = Mathf.Min(goal.y, body.position.y - 0.015f);
            else
                goal.y += Mathf.SmoothStep(0f, 0.85f, Mathf.InverseLerp(0.65f, 2.3f, horizontal));
            float effortLimit = Mathf.Lerp(0.46f, 0.59f, Mathf.InverseLerp(1.4f, 3.2f, horizontal));
            Vector3? face = repositioningGrass ? null : meadow.NearestGrowth(grazing.SnoutProbe(motor));
            SwimToward(goal, effortLimit, face, landing: true);
        }
    }

    /// <summary>True when the snout touches grass inside the plot.</summary>
    bool AtGrass() => grazing.TryGetPatchContact(motor, meadow.Area, out Vector3 contact) &&
        meadow.HasGrowthNear(contact, GrassApproachReach);

    /// <summary>Turns towards a clump; returns the steering used.</summary>
    float FaceGrass(Vector3 target, float effort)
    {
        Vector3 heading = Vector3.ProjectOnPlane(target - body.position, Vector3.up);
        float angle = Vector3.SignedAngle(swimmer.transform.forward, heading, Vector3.up);
        float aligned = 1f - Mathf.InverseLerp(12f, 40f, Mathf.Abs(angle));
        motor.SetCommand(effort * aligned, 0.13f, Mathf.Clamp(angle / 52f, -0.38f, 0.38f), -0.045f);
        return angle;
    }

    /// <summary>Holds position facing the nearest clump.</summary>
    float HoldAtGrass() => FaceGrass(meadow.NearestGrowth(grazing.SnoutProbe(motor)), 0.012f);

    /// <summary>Lands on the plot before grazing.</summary>
    void SettleForGrass(float now)
    {
        if (!AtGrass())
        {
            ApproachMeadow(meadow, now, phaseUntil, 0f);
            return;
        }
        if (now >= phaseUntil)
        {
            meadow.Visited(now);
            ContinueGrass(now);
            return;
        }

        float angle = HoldAtGrass();
        if (Mathf.Abs(angle) > 34f || body.linearVelocity.sqrMagnitude > 0.035f)
            settledSince = now;
        if (now - settledSince < 0.95f) return;

        phase = Phase.Grazing;
        lastBiteAt = now;
        swimmer.gaze.SetExternalFocus(null);
        grazing.SetGrazingArea(true, meadow.Area);
    }

    /// <summary>Bites clumps while walking slowly over the plot.</summary>
    void Graze(float now)
    {
        if (!meadow.IsReady)
        {
            ContinueGrass(now);
            return;
        }

        Vector3 mouth = grazingVisual.SnoutPosition;
        float sinceBite = now - lastBiteAt;
        bool mouthInReach = meadow.HasGrowthNear(mouth, GrassBiteReach);
        if (AtGrass() && sinceBite < (mouthInReach ? 2.5f : 12f))
        {
            Vector3 forward = Vector3.ProjectOnPlane(swimmer.transform.forward, Vector3.up).normalized;
            // Look past the current bite so the feet keep taking the animal through the grass.
            Vector3 scanFrom = mouth + forward * (mouthInReach ? 0.18f : 0f);
            if (meadow.TryFindGrowthAhead(scanFrom, forward, out Vector3 target))
            {
                FaceGrass(target, 0.48f);
                return;
            }
            if (mouthInReach)
            {
                motor.SetCommand(0.42f, 0.18f, 0f, -0.045f);
                return;
            }
        }

        if (sinceBite >= 2.5f) ApproachMeadow(meadow, now, now + 40f, 0f, reposition: true);
        else HoldAtGrass();
    }

    /// <summary>True when a clump is within bite reach.</summary>
    bool CanBiteGrass(Vector3 contact) =>
        phase == Phase.Grazing && meadow && meadow.HasGrowthNear(contact, GrassBiteReach);

    /// <summary>Reduces the plot coverage after a bite.</summary>
    void OnGrassBite(Vector3 contact, float biteSeconds)
    {
        if (CanBiteGrass(contact) && meadow.GrazeAt(contact, biteSeconds, GrassBiteReach))
            lastBiteAt = Time.time;
    }

    /// <summary>Moves to the next clump or finishes grazing.</summary>
    void ContinueGrass(float now)
    {
        grazing.SetGrazingArea(true);
        if (TrySeekGrass(now, continuing: true)) return;
        foreach (var plot in plots)
        {
            if (!plot.IsPlanted) continue;
            if (phase != Phase.WaitingForGrass)
            {
                phase = Phase.WaitingForGrass;
                wanderingTarget.gameObject.SetActive(true);
                SetGoal(wanderingTarget.transform);
            }
            phaseUntil = now + 0.5f;
            return;
        }
        FinishForaging(now);
    }

    /// <summary>Rule-based steering towards a point (local control).</summary>
    void SwimToward(Vector3 goal, float limit, Vector3? face = null, bool landing = false, bool stopAtGoal = false)
    {
        Vector3 offset = goal - body.position;
        Vector3 horizontal = Vector3.ProjectOnPlane(offset, Vector3.up);
        Vector3 heading = horizontal.sqrMagnitude < 0.16f && face.HasValue
            ? Vector3.ProjectOnPlane(face.Value - body.position, Vector3.up) : horizontal;
        float steer = heading.sqrMagnitude > 0.01f
            ? Mathf.Clamp(Vector3.SignedAngle(swimmer.transform.forward, heading, Vector3.up) / 45f, -1f, 1f) : 0f;
        float effort = Mathf.Lerp(stopAtGoal ? 0f : 0.025f, limit, Mathf.InverseLerp(0.14f, 1.8f, horizontal.magnitude)) *
            (1f - 0.92f * Mathf.Abs(steer));
        bool free = ClearRoute(body.position, body.position + body.transform.forward * 0.9f, 0.22f);
        if (!free)
        {
            // Let the existing obstacle policy choose a route around the obstruction.
            swimmer.SetEvaluationRuleControl(false);
            swimmer.SetEvaluationRunning(true);
            return;
        }
        float vertical = Mathf.Clamp(offset.y * 2f - body.linearVelocity.y * 0.6f, -0.71f, 0.86f);
        if (landing && horizontal.sqrMagnitude < 0.65f && !motor.IsGrounded)
            vertical = Mathf.Min(vertical, -0.23f);
        swimmer.SetEvaluationRuleControl(true);
        motor.SetCommand(effort, 0.38f, steer, vertical, effort * 0.36f);
    }

    /// <summary>True when the visitor's head is inside the manatee's field of view.</summary>
    bool VisitorVisible()
    {
        Vector3 eye = swimmer.gaze.vision.eyes.position;
        Vector3 offset = eyes.position - eye;
        return offset.sqrMagnitude < 25f && Vector3.Angle(swimmer.transform.forward, offset) < 75f &&
            ClearRoute(eye, eyes.position, 0.05f);
    }

    /// <summary>Occasional glances at the visitor or scene points while patrolling.</summary>
    void UpdateGlance(float now)
    {
        if (now < glanceUntil || now < nextGlance) return;
        nextGlance = now + Random.Range(2.8f, 5f);
        swimmer.gaze.SetExternalFocus(null);
        if (visitorMotion > 0.1f && VisitorVisible())
        {
            swimmer.gaze.SetExternalFocus(eyes);
            glanceUntil = now + 1.8f;
            return;
        }
        swimmer.gaze.vision.ScanVisible();
        foreach (var candidate in swimmer.gaze.vision.Detections)
        {
            if (System.Array.IndexOf(points, candidate) < 0 ||
                swimmer.gaze.TargetAngles(candidate).sqrMagnitude < 9f) continue;
            swimmer.gaze.SetExternalFocus(candidate.transform);
            glanceUntil = now + Random.Range(1f, 2.4f);
            break;
        }
    }

    /// <summary>Slow look-around during rest.</summary>
    void UpdateRestLook(float now)
    {
        bool resting = phase == Phase.Rest && activities.Current == MManateeActivities.Phase.Resting;
        if (resting)
        {
            swimmer.gaze.RelaxLook();
            if (now >= nextRestGlance && restLookPoints.Length > 0)
            {
                restPointIndex = (restPointIndex + 1) % restLookPoints.Length;
                Vector3 point = restLookPoints[restPointIndex];
                point.z = Mathf.Max(0.1f, point.z);
                Vector2 angles = MVisualAttentionSensor.Angles(point);
                restLookGoal = new Vector2(Mathf.Clamp(angles.x, -6f, 6f), Mathf.Clamp(angles.y, -2.5f, 2.5f));
                restGlanceUntil = now + Random.Range(1.8f, 2.5f);
                nextRestGlance = restGlanceUntil + Random.Range(1.7f, 2.7f);
            }
        }
        if (!resting || now >= restGlanceUntil) restLookGoal = Vector2.zero;
        restLook = Vector2.SmoothDamp(restLook, restLookGoal, ref restLookVelocity, 0.65f, 9f, Time.fixedDeltaTime);
        activities.SetRestLook(restLook);
    }

    /// <summary>Look-around while walking on the bottom.</summary>
    void UpdateWalkLook(float now)
    {
        bool walking = motor.IsBottomWalking && phase is (Phase.Pursuit or Phase.SeekingGrass or Phase.WaitingForGrass) &&
            Vector3.ProjectOnPlane(body.linearVelocity, Vector3.up).sqrMagnitude > 0.0009f;
        if (walking && now >= nextWalkGlance)
        {
            walkLookPoint = ChooseWalkLookPoint();
            walkGlanceUntil = now + Random.Range(1.4f, 2.1f);
            nextWalkGlance = walkGlanceUntil + Random.Range(1.5f, 2.6f);
        }

        Vector2 target = Vector2.zero;
        if (walking && now < walkGlanceUntil)
        {
            Vector3 offset = walkLookPoint - swimmer.gaze.vision.eyes.position;
            Vector2 angles = MVisualAttentionSensor.Angles(Quaternion.Inverse(swimmer.gaze.NeutralFrame) * offset);
            if (Mathf.Abs(angles.x) < 45f)
                target = new Vector2(Mathf.Clamp(angles.x * 0.65f, -6f, 6f), Mathf.Clamp(angles.y, -2f, 2f));
        }

        float dt = Time.fixedDeltaTime;
        walkLook = Vector2.SmoothDamp(walkLook, target, ref walkLookVelocity, 0.5f, 11f, dt);
        walkLookWeight = Mathf.MoveTowards(walkLookWeight, walking ? 1f : 0f, 2.8f * dt);
        swimmer.gaze.rig.SetWalkLook(walkLook, walkLookWeight);
    }

    /// <summary>Picks a point to look at while walking.</summary>
    Vector3 ChooseWalkLookPoint()
    {
        var vision = swimmer.gaze.vision;
        vision.ScanVisible();
        walkGlanceSide = -walkGlanceSide;
        foreach (var candidate in vision.Detections)
        {
            if (System.Array.IndexOf(points, candidate) < 0) continue;
            Vector3 offset = candidate.Position - vision.eyes.position;
            Vector2 angles = MVisualAttentionSensor.Angles(Quaternion.Inverse(swimmer.gaze.NeutralFrame) * offset);
            if (angles.x * walkGlanceSide is >= 4f and <= 35f && Mathf.Abs(angles.y) < 20f)
                return candidate.Position;
        }

        return vision.eyes.position + swimmer.gaze.NeutralFrame * new Vector3(walkGlanceSide * 0.31f, 0.03f, 2.4f);
    }

    /// <summary>Selects a reachable breathing approach when the scheduled surface visit is due.</summary>
    bool TrySeekAir(float now)
    {
        if (!breathing.Prepare(lowerSurface, breath.WaterSurface, wanderingTarget.transform, hull, body,
            body.position, body.rotation, null, 0, ClearRoute, nearSwimmer: true, columnRadius: 1.15f))
        {
            breathAt = now + 3f;
            return false;
        }

        activities.Cancel(blendRest: true);
        phase = Phase.SeekingAir;
        phaseUntil = now + 12f;
        assistAt = now + 3f;
        visitGoal.position = breathing.ApproachPosition;
        SetGoal(visitGoal);
        return true;
    }

    /// <summary>Starts the breathing animation at the surface.</summary>
    void BeginBreathing(float now)
    {
        phase = Phase.Breathing;
        phaseUntil = now;
        breathing.BeginFloating(breath);
        swimmer.SetEvaluationRuleControl(true);
    }

    /// <summary>Sends the breathing ripple origin to the water shader.</summary>
    void UpdateRipples(float now)
    {
        Vector3 nose = breath.NostrilPosition;
        if (nose.y < breath.WaterSurface.position.y - 0.04f || now < phaseUntil) return;
        phaseUntil = now + 3f;
        water.GetPropertyBlock(waterProperties);
        waterProperties.SetVector(RippleOrigin, new Vector4(nose.x, nose.z, now, 1f));
        water.SetPropertyBlock(waterProperties);
    }

    /// <summary>Sphere sweep test between two points.</summary>
    bool ClearRoute(Vector3 from, Vector3 to, float radius)
    {
        Vector3 delta = to - from;
        return delta.sqrMagnitude < 0.0001f || !gameObject.scene.GetPhysicsScene().SphereCast(
            from, radius, delta.normalized, out _, delta.magnitude, swimmer.spawnObstacleLayers,
            QueryTriggerInteraction.Ignore);
    }
}
