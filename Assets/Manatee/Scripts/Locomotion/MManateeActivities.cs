using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Rule-based activity state machine shared by the VR experiment, the showcase and training breaks:
/// lettuce feeding, approaching and grazing grass, resting (belly-up or prone), seeking air and breathing.
/// </summary>
/// <remarks>The learned policy swims between activities; this component takes the motor only while an
/// activity runs (<see cref="Tick"/> returns true).</remarks>
[DisallowMultipleComponent]
[RequireComponent(typeof(MSwimMotor))]
public sealed class MManateeActivities : MonoBehaviour
{
    /// <summary>Activity currently running.</summary>
    internal enum Phase { Idle, Lettuce, ApproachingGrass, Grazing, Resting, LeavingRest, SeekingAir, Breathing }

    /// <summary>Default grazing area.</summary>
    [Header("Food")]
    [SerializeField] BoxCollider grassArea;
    /// <summary>Maximum distance at which food is noticed.</summary>
    [SerializeField, Min(0.1f)] float foodSearchRadius = 6f;
    /// <summary>Seconds before the first lettuce and the first grazing can start.</summary>
    [SerializeField, Min(0f)] float firstLettuceAfter = 3f;
    [SerializeField, Min(0f)] float firstGrassAfter = 18f;
    /// <summary>Minimum seconds between two grazing sessions.</summary>
    [SerializeField, Min(1f)] float grassCooldown = 35f;
    /// <summary>Duration of a grazing session.</summary>
    [SerializeField, Min(0.1f)] float grazingSeconds = 5f;
    /// <summary>Time limit to reach the grass before giving up.</summary>
    [SerializeField, Min(1f)] float grassApproachSeconds = 24f;
    /// <summary>Seconds before the lettuce is replenished (0 = one lettuce per session).</summary>
    [Tooltip("Seconds before replenishing the lettuce. Zero provides one lettuce per play session.")]
    [SerializeField, Min(0f)] float lettuceRegrowSeconds = 70f;

    MSwimMotor motor;
    Collider hull;
    MBottomContact bottom;
    MBottomGrazing grazing;
    MLettuceFeeding lettuce;
    MBellyUpRestVisual bellyUp;
    MProneRestVisual prone;
    MBreathVisual breath;
    MBreathTrainingTask breathPlan;
    Transform waterSurface;
    LayerMask obstacleLayers;
    Vector3 originalFoodPosition, originalFoodScale, grassPoint, grassHeading;
    Quaternion originalFoodRotation;
    Vector4 entryCommand;
    bool learnedGrazing;
    BoxCollider activeGrassArea;
    float deadline, lettuceAt, grassAt, regrowAt = float.PositiveInfinity;
    int restIndex;

    /// <summary>Current activity.</summary>
    internal Phase Current { get; private set; }
    /// <summary>The lettuce feeding component.</summary>
    internal MLettuceFeeding Lettuce => lettuce;
    /// <summary>Default grazing area.</summary>
    internal BoxCollider GrassArea => grassArea;
    /// <summary>Height of the body pivot above the bottom of the hull.</summary>
    internal float BodyHeight => hull ? motor.transform.position.y - hull.bounds.min.y : 0.4f;
    /// <summary>True while grazing on the bottom.</summary>
    internal bool IsGrazing => grazing && grazing.IsGrazing;
    /// <summary>True when the current activity can be interrupted to go breathe.</summary>
    internal bool MayInterruptForAir => Current is Phase.ApproachingGrass or Phase.Resting or Phase.LeavingRest ||
        (Current == Phase.Lettuce && lettuce.Current == MLettuceFeeding.Phase.Approaching);

    /// <summary>Caches components, the water surface and the obstacle layers.</summary>
    internal void Initialize(Transform surface, LayerMask obstacles, float now)
    {
        motor = GetComponent<MSwimMotor>();
        hull = motor.Body.GetComponent<Collider>();
        bottom = GetComponent<MBottomContact>();
        grazing = GetComponent<MBottomGrazing>();
        lettuce = GetComponent<MLettuceFeeding>();
        bellyUp = GetComponentInChildren<MBellyUpRestVisual>();
        prone = GetComponentInChildren<MProneRestVisual>();
        breath = motor.BreathVisual;
        waterSurface = surface;
        obstacleLayers = obstacles;
        lettuceAt = now + firstLettuceAfter;
        grassAt = now + firstGrassAfter;
        if (lettuce && lettuce.Lettuce)
        {
            originalFoodPosition = lettuce.Lettuce.position;
            originalFoodRotation = lettuce.Lettuce.rotation;
            originalFoodScale = lettuce.Lettuce.localScale;
        }
    }

    /// <summary>Starts lettuce or grazing when either is due and reachable.</summary>
    internal bool TryForage(float now)
    {
        if (!isActiveAndEnabled || !motor || Current != Phase.Idle) return false;
        if (now >= lettuceAt)
        {
            lettuceAt = now + 5f;
            if (TryBeginLettuce(now)) return true;
        }
        if (now < grassAt) return false;
        grassAt = now + 7f;
        return TryBeginGrazing(now);
    }

    /// <summary>Starts the scripted lettuce sequence.</summary>
    internal bool TryBeginLettuce(float now)
    {
        if (!isActiveAndEnabled || !motor || Current != Phase.Idle || !lettuce) return false;
        if (now >= regrowAt)
        {
            if (lettuce.Consumed) lettuce.PlaceServing(originalFoodPosition, originalFoodRotation, originalFoodScale);
            regrowAt = float.PositiveInfinity;
        }
        if (!lettuce.FoodAvailable || !NearAndClear(lettuce.Lettuce.position)) return false;
        lettuce.Play();
        Current = Phase.Lettuce;
        float travel = Vector3.Distance(motor.Body.position, lettuce.Lettuce.position);
        deadline = now + Mathf.Max(25f, 12f + travel / 0.38f);
        return true;
    }

    /// <summary>Starts approaching the grass.</summary>
    internal bool TryBeginGrazing(float now)
    {
        if (!isActiveAndEnabled || !motor || Current != Phase.Idle || !grazing || !bottom || !grassArea || !grassArea.enabled ||
            !grassArea.gameObject.activeInHierarchy) return false;
        Vector3 center = grassArea.bounds.center;
        if (!TryFindFloor(center + Vector3.up * 2f, 5f, out RaycastHit floor)) return false;
        grassPoint = floor.point;
        Vector3 approach = grassPoint + Vector3.up * (BodyHeight + 0.10f);
        if (!NearAndClear(approach)) return false;
        activeGrassArea = grassArea;
        Current = Phase.ApproachingGrass;
        float travel = Vector3.ProjectOnPlane(approach - motor.Body.position, Vector3.up).magnitude;
        deadline = now + Mathf.Max(grassApproachSeconds, 17f + travel / 0.31f);
        return true;
    }

    /// <summary>Starts eating when the policy has swum to the food (lettuce in reach or grass under the snout).</summary>
    internal bool TryEatAfterSwimming(bool onBottom, float now, float pickupRadius = 0f, BoxCollider patch = null)
    {
        if (!isActiveAndEnabled || !motor || Current != Phase.Idle) return false;
        if (!onBottom)
        {
            if (!lettuce) return false;
            bool reached = pickupRadius > 0f ? lettuce.TryGrabWithinRadius(pickupRadius) :
                lettuce.TryGrabAfterSwimming(motor.Body.linearVelocity.magnitude);
            if (!reached) return false;
            motor.Stop();
            Current = Phase.Lettuce;
            return true;
        }
        BoxCollider area = patch ? patch : grassArea;
        if (!grazing || !grazing.CanGrazeAt(motor, area)) return false;
        activeGrassArea = area;
        learnedGrazing = true;
        BeginGrazing(now);
        return true;
    }

    /// <summary>Switches to the grazing phase.</summary>
    void BeginGrazing(float now)
    {
        grassHeading = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Current = Phase.Grazing;
        deadline = now + grazingSeconds;
    }

    /// <summary>Raycasts down onto the walkable floor.</summary>
    internal bool TryFindFloor(Vector3 origin, float distance, out RaycastHit hit)
    {
        hit = default;
        return bottom && gameObject.scene.GetPhysicsScene().Raycast(origin, Vector3.down,
            out hit, distance, bottom.floorLayers, QueryTriggerInteraction.Ignore) &&
            hit.normal.y >= Mathf.Cos(bottom.maxFloorSlope * Mathf.Deg2Rad);
    }

    /// <summary>Plans a breathing ascent and starts seeking air.</summary>
    internal bool TryBeginBreathing(MBreathTrainingTask plan, Transform target, BoxCollider arena, float now)
    {
        if (!isActiveAndEnabled || !motor || Current != Phase.Idle || !breath || !waterSurface ||
            !target || breath.IsRunning)
            return false;
        BoxCollider lower = plan.ResolveSurface(breath);
        if (!lower || !plan.Prepare(lower, waterSurface, target, hull, motor.Body, motor.Body.position, motor.Body.rotation,
            arena, 0, ClearRoute, nearSwimmer: true)) return false;
        breathPlan = plan;
        Current = Phase.SeekingAir;
        deadline = now + 30f;
        return true;
    }

    /// <summary>Starts a rest that lasts until <paramref name="until"/>.</summary>
    internal bool BeginRest(float until)
    {
        if (!isActiveAndEnabled || !motor || Current != Phase.Idle || !prone) return false;
        entryCommand = motor.Request;
        int choice = motor.IsGrounded ? 0 : restIndex++ % 3;
        if (choice == 2 && bellyUp) bellyUp.SetResting(true);
        else prone.SetMode(choice == 1 ? MProneRestVisual.Mode.NeckDown : MProneRestVisual.Mode.BellyDown);
        motor.SetTrainingRest(true);
        deadline = until;
        Current = Phase.Resting;
        return true;
    }

    /// <summary>Advances the running activity; returns true while it owns the motor.</summary>
    internal bool Tick(float now)
    {
        if (!isActiveAndEnabled || !motor) return false;
        switch (Current)
        {
            case Phase.Lettuce:
                if (lettuce.Current == MLettuceFeeding.Phase.Approaching &&
                    (now >= deadline || !lettuce.FoodAvailable || !ClearRoute(lettuce.Lettuce.position))) return Finish();
                if (lettuce.Drive(motor, Vector4.zero, 0f)) return true;
                if (lettuce.Consumed && lettuceRegrowSeconds > 0f) regrowAt = now + lettuceRegrowSeconds;
                return Finish();
            case Phase.ApproachingGrass:
                if (now >= deadline || !grassArea || !grassArea.gameObject.activeInHierarchy || !grassArea.enabled)
                    return FinishGrass(now);
                if (!grazing.IsGrazing) return ApproachGrass(now);
                BeginGrazing(now);
                goto case Phase.Grazing;
            case Phase.Grazing:
                if (now >= deadline || (!grazing.IsGrazing && !(learnedGrazing && grazing.CanGrazeAt(motor, activeGrassArea))))
                    return FinishGrass(now);
                motor.SetCommand(0.4f, 0.24f, Steering(grassHeading), -0.08f);
                return true;
            case Phase.Resting:
                if (now < deadline)
                {
                    float swim = bellyUp && bellyUp.IsPlaying ? bellyUp.SwimWeight : prone.IsPlaying ? prone.SwimWeight : 0f;
                    Vector4 command = Vector4.Lerp(new Vector4(0.08f, 0.04f, 0f, 0f), entryCommand, swim);
                    motor.SetCommand(command.x, command.y, command.z, command.w);
                    return true;
                }
                ReleaseRest();
                Current = Phase.LeavingRest;
                goto case Phase.LeavingRest;
            case Phase.LeavingRest:
                motor.SetCommand(0.08f, 0.04f, 0f, 0f);
                if ((prone && prone.IsPlaying) || (bellyUp && bellyUp.IsPlaying)) return true;
                return Finish();
            case Phase.SeekingAir:
                if (now >= deadline || !breath || !breath.isActiveAndEnabled) return Finish();
                if (!breathPlan.AtLowerSurface(motor.Body, hull) || !breath.TryStartFloating())
                {
                    SwimToAirColumn(breathPlan.ApproachPosition);
                    return true;
                }
                Current = Phase.Breathing;
                breathPlan.BeginFloating(breath);
                motor.Stop();
                return true;
            case Phase.Breathing:
                if (breath && breath.IsRunning) return true;
                return Finish();
            default:
                return false;
        }
    }

    /// <summary>Scripted swim towards the breathing column.</summary>
    void SwimToAirColumn(Vector3 goal)
    {
        Vector3 offset = goal - motor.Body.position;
        Vector3 horizontal = Vector3.ProjectOnPlane(offset, Vector3.up);
        float distance = horizontal.magnitude;
        float steering = distance > 0.3f ? Steering(horizontal) : 0f;
        float effort = Mathf.Lerp(0.035f, 0.63f, Mathf.InverseLerp(0.30f, 2.6f, distance));
        effort *= 1f - 0.85f * Mathf.Abs(steering);
        float vertical = Mathf.Clamp((offset.y - Mathf.SmoothStep(0f, 0.8f, distance / 2f)) * 1.6f, -0.18f, 0.85f);
        motor.SetCommand(effort, 0.38f, steering, vertical, 0.24f * effort);
    }

    /// <summary>Scripted approach to the grass; returns false when it fails.</summary>
    bool ApproachGrass(float now)
    {
        Vector3 body = motor.Body.position;
        Vector3 horizontal = Vector3.ProjectOnPlane(grassPoint - body, Vector3.up);
        float distance = horizontal.magnitude;
        float desiredHeight = grassPoint.y + BodyHeight - 0.04f;
        float travellingHeight = Mathf.Max(body.y, desiredHeight + Mathf.SmoothStep(0f, 1.15f, (distance - 2.3f) / 3f));
        float descent = 1f - Mathf.SmoothStep(0f, 1f, (distance - 0.6f) / 1.7f);
        float vertical = Mathf.Clamp((Mathf.Lerp(travellingHeight, desiredHeight, descent) - body.y) * 1.5f, -0.65f, 0.55f);
        if (distance < 0.65f && !motor.IsGrounded) vertical = Mathf.Min(vertical, -0.22f);
        Vector3 heading = distance > 0.25f ? horizontal : transform.forward;
        if (!ClearRoute(body + heading.normalized * Mathf.Min(distance, 1.5f))) return FinishGrass(now);
        float steer = Steering(heading);
        float effort = motor.IsGrounded ? 0.42f : Mathf.Lerp(0.035f, 0.53f, Mathf.InverseLerp(0.30f, 2.5f, distance));
        effort *= 1f - 0.8f * Mathf.Abs(steer);
        motor.SetCommand(effort, 0.30f, steer, vertical, 0.18f * effort);
        return true;
    }

    /// <summary>Steering command towards a horizontal heading.</summary>
    float Steering(Vector3 heading) => Mathf.Clamp(Vector3.SignedAngle(transform.forward, heading, Vector3.up) / 42f, -1f, 1f);
    /// <summary>True when <paramref name="position"/> is within search radius and reachable.</summary>
    internal bool NearAndClear(Vector3 position) => (position - motor.Body.position).sqrMagnitude <=
        foodSearchRadius * foodSearchRadius && ClearRoute(position);

    /// <summary>True when the body can sweep to <paramref name="position"/>.</summary>
    bool ClearRoute(Vector3 position)
    {
        float radius = hull ? Mathf.Min(hull.bounds.extents.x, hull.bounds.extents.z) * 0.9f : 0.35f;
        return ClearRoute(motor.Body.position, position, radius);
    }

    /// <summary>Sphere sweep test between two points.</summary>
    bool ClearRoute(Vector3 origin, Vector3 position, float radius)
    {
        Vector3 delta = position - origin;
        float distance = delta.magnitude;
        return distance < 0.01f || !gameObject.scene.GetPhysicsScene().SphereCast(origin,
            radius, delta / distance, out _, distance, obstacleLayers, QueryTriggerInteraction.Ignore);
    }

    /// <summary>Ends grazing and starts its cooldown.</summary>
    bool FinishGrass(float now)
    {
        grassAt = now + grassCooldown;
        return Finish();
    }

    /// <summary>Returns to idle.</summary>
    bool Finish()
    {
        Cancel();
        return false;
    }

    /// <summary>Stops any rest pose.</summary>
    void ReleaseRest()
    {
        if (prone) prone.SetMode(MProneRestVisual.Mode.Swimming);
        if (bellyUp) bellyUp.SetResting(false);
        if (motor) motor.SetTrainingRest(false);
    }

    /// <summary>Sets the head angles used during rest.</summary>
    internal void SetRestLook(Vector2 angles)
    {
        if (prone) prone.RestLook = angles;
        if (bellyUp) bellyUp.RestLook = angles;
    }

    /// <summary>Aborts the activity and restores food and poses.</summary>
    internal void Cancel(bool blendRest = false)
    {
        if (Current == Phase.Idle) return;
        if (Current == Phase.Breathing && breath && breath.IsRunning) breath.ResetBreath();
        breathPlan?.Reset();
        breathPlan = null;
        if (lettuce) lettuce.Cancel();
        if (blendRest && Current is (Phase.Resting or Phase.LeavingRest))
        {
            ReleaseRest();
        }
        else
        {
            if (prone) prone.Cancel();
            if (bellyUp) bellyUp.Cancel();
            if (motor)
            {
                motor.SetTrainingRest(false);
                motor.Stop();
            }
        }
        Current = Phase.Idle;
        learnedGrazing = false;
        activeGrassArea = null;
    }

    void OnDisable() => Cancel();
}
