using Unity.MLAgents;
using Unity.MLAgents.Policies;
using UnityEngine;

/// <summary>
/// Desktop showcase (scene 02): the trained policy swims along an invisible route and, between laps, the
/// manatee eats lettuce, grazes, rests and surfaces to breathe. Can run automatically or on request from the
/// Inspector (<see cref="RequestAction"/>).
/// </summary>
/// <remarks>The policy runs in evaluation mode (<see cref="ManateeLocomotionAgentBase.ConfigureEvaluation"/>);
/// this script only changes the goal and hands the body to <see cref="MManateeActivities"/> for activities.</remarks>
[DefaultExecutionOrder(-250)]
public sealed class MManateeShowcase : MonoBehaviour
{
    /// <summary>Showcase mode selected in the Inspector.</summary>
    public enum ActionMode { Automatic, Rest, Graze, Breathe }

    /// <summary>Internal sequencing phase.</summary>
    enum Phase { Swimming, Breathing, FindingLettuce, FindingGrass, Activity, Rest, Holding }

    /// <summary>The manatee agent running the trained policy.</summary>
    [SerializeField] MObstacleAvoidanceAgent swimmer;
    /// <summary>Activity state machine of the manatee.</summary>
    [SerializeField] MManateeActivities activities;
    /// <summary>Invisible wandering goal that defines the swimming route.</summary>
    [SerializeField] SmoothWanderingTarget route;
    /// <summary>Goal transform reused for food approaches.</summary>
    [SerializeField] Transform destination;
    /// <summary>Water surface used for breathing.</summary>
    [SerializeField] Transform surface;
    /// <summary>Lettuce object placed at the serving spots.</summary>
    [SerializeField] Transform serving;
    /// <summary>Positions where the lettuce is served, used in turn.</summary>
    [SerializeField] Transform[] servingSpots;
    /// <summary>Seconds of free swimming between activities.</summary>
    [SerializeField, Min(2f)] float swimSeconds = 13f;
    /// <summary>Rest duration in seconds.</summary>
    [SerializeField, Min(1f)] float restSeconds = 3f;
    /// <summary>Time the policy has to reach food before the approach is assisted.</summary>
    [SerializeField, Min(3f)] float foodPolicySeconds = 13f;
    /// <summary>Grip distance at which the lettuce is picked up.</summary>
    [SerializeField, Min(0.1f)] float lettucePickupRadius = 0.65f;
    /// <summary>Takes over with simple steering when the policy makes no progress towards food.</summary>
    [SerializeField] bool assistStalledApproaches = true;

    MSwimMotor motor;
    MBreathVisual breath;
    Vector3 servingScale, servingSpot, foodBearing, startingPosition, startingTarget;
    Quaternion servingRotation, startingRotation;
    Phase phase;
    int nextActivity, nextServing;
    float phaseTime, swimWithoutProgress, lastRouteDistance;
    bool usePolicy, assisting, initialized;

    /// <summary>True while the manatee is breathing at the surface.</summary>
    public bool TakingAir => phase == Phase.Breathing;
    /// <summary>Mode requested from the Inspector.</summary>
    public ActionMode SelectedAction { get; private set; }

    /// <summary>Validates references and stores the starting pose.</summary>
    void Awake()
    {
        if (!swimmer || !activities || !route || !destination || !surface)
        {
            Debug.LogError("Assign the required manatee showcase references.", this);
            enabled = false;
            return;
        }

        motor = swimmer.Motor;
        startingPosition = motor.Body.position;
        startingRotation = motor.Body.rotation;
        startingTarget = route.transform.position;
        var auditory = swimmer.GetComponent<MAuditoryAttentionController>();
        swimmer.auditory = auditory;
        swimmer.gaze.auditory = auditory;
        usePolicy = swimmer.GetComponent<BehaviorParameters>().Model;
        if (!usePolicy)
        {
            swimmer.GetComponent<DecisionRequester>().enabled = false;
            swimmer.enabled = false;
        }
        swimmer.ConfigureEvaluation(route.transform);
    }

    /// <summary>Puts the agent in evaluation mode and starts the sequence.</summary>
    void Start()
    {
        if (serving)
        {
            servingScale = serving.localScale;
            servingRotation = serving.localRotation;
        }
        breath = motor.BreathVisual;
        initialized = true;
        RestartSequence();
    }

    /// <summary>Restarts the sequence when re-enabled.</summary>
    void OnEnable()
    {
        if (initialized) RestartSequence();
    }

    /// <summary>Resets the manatee and the route to their starting state.</summary>
    void RestartSequence()
    {
        motor.Body.position = startingPosition;
        motor.Body.rotation = startingRotation;
        motor.Body.linearVelocity = motor.Body.angularVelocity = Vector3.zero;
        route.RestartAt(startingTarget);
        activities.Initialize(surface, swimmer.spawnObstacleLayers, Time.time);
        if (serving) serving.gameObject.SetActive(false);
        nextActivity = nextServing = 0;
        SelectedAction = ActionMode.Automatic;
        ResumeSwimming();
    }

    /// <summary>Selects automatic sequencing or requests a specific activity for the showcase.</summary>
    public void RequestAction(ActionMode action)
    {
        if (!Application.isPlaying || !initialized || !isActiveAndEnabled ||
            (action == SelectedAction && phase != Phase.Holding)) return;

        activities.Cancel(blendRest: true);
        if (breath && breath.IsRunning) breath.ResetBreath();
        if (serving) serving.gameObject.SetActive(false);
        SelectedAction = action;

        bool started = action switch
        {
            ActionMode.Rest => BeginRest(float.PositiveInfinity),
            ActionMode.Graze => BeginGrass(),
            ActionMode.Breathe => BeginBreathing(),
            _ => false
        };
        if (!started) FinishAction();
    }

    /// <summary>Advances the current phase.</summary>
    void FixedUpdate()
    {
        float now = Time.time;
        float elapsed = now - phaseTime;
        switch (phase)
        {
            case Phase.Swimming:
                SwimRoute();
                if (elapsed >= swimSeconds) StartNextActivity(now);
                break;
            case Phase.Breathing:
                if (breath.IsRunning) break;
                FinishAction();
                break;
            case Phase.FindingLettuce:
                FollowLettuce(now, elapsed);
                break;
            case Phase.FindingGrass:
                FollowGrass(now, elapsed);
                break;
            case Phase.Activity:
            case Phase.Rest:
                if (activities.Tick(now)) break;
                FinishAction();
                break;
        }
    }

    /// <summary>Chooses the next activity in automatic mode.</summary>
    void StartNextActivity(float now)
    {
        switch (nextActivity++ % 4)
        {
            case 0:
                if (!BeginBreathing() && breath) ResumeSwimming();
                break;
            case 1:
                if (!serving || servingSpots.Length == 0) return;
                // Choose a fixed point close enough to keep the approach in a single shot.
                Transform spot = servingSpots[nextServing++ % servingSpots.Length];
                foreach (Transform option in servingSpots)
                    if (Vector3.Distance(motor.Body.position, option.position) + 2f <
                        Vector3.Distance(motor.Body.position, spot.position)) spot = option;
                servingSpot = spot.position;
                activities.Lettuce.PlaceServing(servingSpot, servingRotation, servingScale);
                foodBearing = PlanarDirection(servingSpot - motor.Body.position);
                destination.position = LettuceStandOff();
                AimAt(destination, serving);
                Begin(Phase.FindingLettuce);
                break;
            case 2:
                BeginGrass();
                break;
            default:
                BeginRest(now + restSeconds);
                break;
        }
    }

    /// <summary>Starts a breathing trip to the surface.</summary>
    bool BeginBreathing()
    {
        if (!breath) return false;
        ControlWithRules();
        motor.Stop();
        swimmer.gaze.SetExternalFocus(null);
        breath.StartBreath();
        if (!breath.IsRunning) return false;
        Begin(Phase.Breathing);
        return true;
    }

    /// <summary>Starts swimming to the grass.</summary>
    bool BeginGrass()
    {
        var grass = activities.GrassArea;
        if (!grass || !grass.enabled || !grass.gameObject.activeInHierarchy) return false;
        Vector3 meadow = grass.bounds.center;
        if (!activities.TryFindFloor(meadow + Vector3.up * 2f, 5f, out RaycastHit floor)) return false;
        destination.position = floor.point + Vector3.up * (activities.BodyHeight + 0.03f);
        AimAt(destination, destination);
        Begin(Phase.FindingGrass);
        return true;
    }

    /// <summary>Starts a rest.</summary>
    bool BeginRest(float until)
    {
        if (!activities.BeginRest(until)) return false;
        ControlWithRules();
        swimmer.gaze.SetExternalFocus(null);
        Begin(Phase.Rest);
        return true;
    }

    /// <summary>Returns to free swimming after an activity.</summary>
    void FinishAction()
    {
        if (serving) serving.gameObject.SetActive(false);
        if (SelectedAction == ActionMode.Automatic)
        {
            ResumeSwimming();
            return;
        }

        ControlWithRules();
        swimmer.gaze.SetExternalFocus(null);
        motor.Stop();
        Begin(Phase.Holding);
    }

    /// <summary>Policy approach to the lettuce, with optional assistance.</summary>
    void FollowLettuce(float now, float elapsed)
    {
        serving.position = servingSpot + Vector3.up * (Mathf.Sin(elapsed * 1.45f) * 0.035f);
        Vector3 delta = serving.position - motor.Body.position;
        if (activities.TryEatAfterSwimming(false, now, lettucePickupRadius))
        {
            ControlWithRules();
            Begin(Phase.Activity);
            return;
        }
        if (elapsed >= foodPolicySeconds && (!usePolicy || assistStalledApproaches) && activities.TryBeginLettuce(now))
        {
            ControlWithRules();
            Begin(Phase.Activity);
            return;
        }
        if (elapsed >= 40f)
        {
            serving.gameObject.SetActive(false);
            ResumeSwimming();
            return;
        }
        if (Vector3.ProjectOnPlane(delta, Vector3.up).sqrMagnitude > 4f)
            foodBearing = Vector3.Slerp(foodBearing, PlanarDirection(delta), Time.fixedDeltaTime * 1.8f);
        destination.position = LettuceStandOff();
        if (!usePolicy || (assistStalledApproaches && elapsed >= foodPolicySeconds))
        {
            ControlWithRules();
            SwimToward(destination.position, 0.49f);
        }
    }

    /// <summary>Policy approach to the grass.</summary>
    void FollowGrass(float now, float elapsed)
    {
        if (activities.TryEatAfterSwimming(true, now) ||
            (elapsed >= foodPolicySeconds && (!usePolicy || assistStalledApproaches) && activities.TryBeginGrazing(now)))
        {
            ControlWithRules();
            Begin(Phase.Activity);
        }
        else if (elapsed >= (SelectedAction == ActionMode.Graze ? 65f : 33f)) FinishAction();
        else if (!usePolicy || (assistStalledApproaches && elapsed >= foodPolicySeconds))
        {
            ControlWithRules();
            SwimToward(destination.position, 0.42f);
        }
    }

    /// <summary>Body position from which the flippers can grab the lettuce.</summary>
    Vector3 LettuceStandOff() => serving.position - foodBearing * activities.Lettuce.GrabDistance -
        Vector3.up * activities.Lettuce.GrabHeightOffset;

    /// <summary>Horizontal unit direction.</summary>
    Vector3 PlanarDirection(Vector3 direction)
    {
        direction.y = 0f;
        return direction.sqrMagnitude > 0.01f ? direction.normalized : swimmer.transform.forward;
    }

    /// <summary>Lets the policy follow the wandering route.</summary>
    void SwimRoute()
    {
        swimmer.SetExternalTargetVelocity(route.Velocity);
        if (usePolicy && !assistStalledApproaches) return;
        float distance = Vector3.Distance(motor.Body.position, route.transform.position);
        swimWithoutProgress = distance < lastRouteDistance || distance < 1.25f
            ? Mathf.Max(0f, swimWithoutProgress - Time.fixedDeltaTime * 2f)
            : swimWithoutProgress + Time.fixedDeltaTime;
        lastRouteDistance = distance;
        if (usePolicy && !assisting && swimWithoutProgress < 4f) return;
        if (usePolicy && assisting && distance < 0.8f)
        {
            swimWithoutProgress = 0f;
            AimAt(route.transform);
            return;
        }
        ControlWithRules();
        SwimToward(route.transform.position, 0.55f);
    }

    /// <summary>Simple rule-based steering towards a point (assistance).</summary>
    void SwimToward(Vector3 goal, float effortLimit)
    {
        Vector3 offset = goal - motor.Body.position;
        float heightError = offset.y;
        offset.y = 0f;
        float steer = offset.sqrMagnitude > 0.1f
            ? Mathf.Clamp(Vector3.SignedAngle(swimmer.transform.forward, offset, Vector3.up) / 45f, -1f, 1f) : 0f;
        float effort = Mathf.Lerp(0.03f, effortLimit, Mathf.InverseLerp(0.25f, 2.4f, offset.magnitude)) *
            (1f - 0.90f * Mathf.Abs(steer));
        float vertical = Mathf.Clamp(heightError * 1.35f - motor.Body.linearVelocity.y * 0.4f, -0.65f, 0.85f);
        motor.SetCommand(effort, 0.36f, steer, vertical, effort * 0.25f);
    }

    /// <summary>Gives the motor to scripted rules.</summary>
    void ControlWithRules()
    {
        swimmer.SetEvaluationRuleControl(true);
        assisting = true;
    }

    /// <summary>Makes <paramref name="target"/> the policy goal and optionally looks at <paramref name="focus"/>.</summary>
    void AimAt(Transform target, Transform focus = null)
    {
        assisting = false;
        swimmer.SetEvaluationRuleControl(false);
        swimmer.ConfigureEvaluation(target);
        swimmer.SetEvaluationRunning(usePolicy);
        swimmer.gaze.SetExternalFocus(focus);
    }

    /// <summary>Enters a phase and restarts its timer.</summary>
    void Begin(Phase next)
    {
        phase = next;
        phaseTime = Time.time;
    }

    /// <summary>Gives the motor back to the policy on the route.</summary>
    void ResumeSwimming()
    {
        swimWithoutProgress = 0f;
        lastRouteDistance = Vector3.Distance(motor.Body.position, route.transform.position);
        AimAt(route.transform);
        Begin(Phase.Swimming);
    }

    /// <summary>Stops activities and the agent.</summary>
    void OnDisable()
    {
        if (!initialized || !swimmer) return;
        activities.Cancel();
        if (breath && breath.IsRunning) breath.ResetBreath();
        swimmer.gaze.SetExternalFocus(null);
        swimmer.SetEvaluationRuleControl(false);
        swimmer.SetEvaluationRunning(false);
    }
}
