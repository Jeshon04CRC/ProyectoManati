using UnityEngine;

/// <summary>
/// Breathing cycle: swims up, floats to the surface, lifts the nostrils above the water for
/// <see cref="breathSeconds"/>, dives and returns to swimming. Provides the pose weights used by the other visuals.
/// </summary>
[DisallowMultipleComponent]
public sealed class MBreathVisual : MonoBehaviour
{
    /// <summary>Step of the breathing cycle.</summary>
    enum Phase { Idle, SwimmingUp, FloatingUp, Breathing, Diving, ReturningToSwim }

    /// <summary>Ascent speed in m/s while swimming up.</summary>
    internal const float SwimUpSpeed = 0.7f;
    /// <summary>Blend time back into swimming after the dive.</summary>
    const float SwimReturnSeconds = 0.5f;

    /// <summary>Tick in Play mode to perform one breathing cycle.</summary>
    [Tooltip("Enable during Play mode to perform one breathing cycle.")]
    [SerializeField] bool breatheOnce;
    /// <summary>Snout reference (the end of the neck when empty).</summary>
    [Tooltip("Snout reference. Uses the end of the neck when unassigned.")]
    [SerializeField] Transform nostrils;
    /// <summary>Water surface (uses <see cref="surfaceHeight"/> when empty).</summary>
    [Tooltip("Optional reference. Uses Surface Height when unassigned.")]
    [SerializeField] Transform waterSurface;
    /// <summary>Fallback water surface height in world metres.</summary>
    [SerializeField] float surfaceHeight = 7.68f;
    /// <summary>Seconds with the snout above water before descending.</summary>
    [Tooltip("Time in seconds with the snout above water before descent begins.")]
    [SerializeField, Min(0f)] float breathSeconds = 2.5f;
    /// <summary>Vertical distance from snout to surface at which swimming turns into floating.</summary>
    [Tooltip("Vertical distance from snout to surface at which swimming transitions to floating.")]
    [SerializeField, Min(0.05f)] float floatStartDistance = 1f;
    /// <summary>Height of the nostrils above the water while breathing.</summary>
    [SerializeField, Min(0.05f)] float nostrilClearance = 0.12f;
    /// <summary>Depth of the dive after breathing.</summary>
    [SerializeField, Min(0.1f)] float diveDepth = 0.55f;
    /// <summary>Time to lower the snout, follow with the body and release the tail pose.</summary>
    [Tooltip("Time to lower the snout, follow with the body and release the tail pose.")]
    [SerializeField, Min(0.3f)] float diveTransitionSeconds = 1.5f;

    /// <summary>Breathing pose angles in degrees.</summary>
    [Header("Breathing pose")]
    [SerializeField, Min(0f)] float bodyLift = 17f;
    [SerializeField, Min(0f)] float headLift = 22f;
    [SerializeField, Min(0f)] float tailCurve = 14f;
    [SerializeField, Min(0f)] float flipperDrop = 26f;

    MSwimMotor motor;
    Transform noseAnchor;
    Vector3 noseLocalOffset;
    Phase phase;
    float phaseTime, diveHeight, diveProgress, divePoseAtStart;
    bool breathed;

    /// <summary>True during any part of the cycle.</summary>
    internal bool IsRunning => phase != Phase.Idle;
    /// <summary>True while swimming up.</summary>
    internal bool IsSwimmingUp => phase == Phase.SwimmingUp;
    /// <summary>True when the cycle started from the training breathing surface.</summary>
    internal bool IsTrainingBreath { get; private set; }
    /// <summary>True after the last cycle finished.</summary>
    internal bool CompletedCycle { get; private set; }
    /// <summary>Water surface reference.</summary>
    internal Transform WaterSurface => waterSurface;
    /// <summary>World position of the nostrils.</summary>
    internal Vector3 NostrilPosition => noseAnchor.TransformPoint(noseLocalOffset);
    /// <summary>0..1 weight of the breathing pose (head, flipper and tail weights release at different times during the dive).</summary>
    internal float PoseWeight { get; private set; }
    internal float HeadPoseWeight => phase == Phase.Diving ? ReleasePose(0f, 0.48f) : PoseWeight;
    internal float FlipperPoseWeight => phase == Phase.Diving ? ReleasePose(0.08f, 0.68f) : PoseWeight;
    internal float TailPoseWeight => phase == Phase.Diving ? ReleasePose(0.35f, 1f) : PoseWeight;
    /// <summary>0..1 blend back into swimming.</summary>
    internal float SwimReturnBlend => phase == Phase.ReturningToSwim ?
        Mathf.SmoothStep(0f, 1f, phaseTime / SwimReturnSeconds) : 0f;
    /// <summary>Pose angles used by the body, head, tail and flipper visuals.</summary>
    internal float BodyPitch => -bodyLift;
    internal float HeadPitch => -headLift;
    internal float TailPitch => -tailCurve;
    internal float FlipperDrop => flipperDrop;

    /// <summary>Binds to the motor.</summary>
    void OnEnable()
    {
        // VisualControllers is a child of PhysicsRoot and uses its swim motor.
        motor = transform.parent ? transform.parent.GetComponentInParent<MSwimMotor>() : null;
        if (motor) motor.BindBreathVisual(this);
    }

    /// <summary>Context menu: start a breathing cycle.</summary>
    [ContextMenu("Take a breath")]
    public void StartBreath() => TryStartBreath(false);

    /// <summary>Starts a cycle from the training breathing surface.</summary>
    internal bool TryStartFloating() => TryStartBreath(true);

    /// <summary>Starts a cycle if none is running.</summary>
    bool TryStartBreath(bool fromTrainingSurface)
    {
        if (!Application.isPlaying || !isActiveAndEnabled || phase != Phase.Idle) return false;
        if (!motor || motor.BreathVisual != this)
        {
            Debug.LogWarning("MBreathVisual: place this component on VisualControllers beneath a PhysicsRoot with MSwimMotor and use one breathing controller per physical root.", this);
            return false;
        }
        if (!ResolveNoseAnchor())
        {
            Debug.LogWarning("MBreathVisual: no snout reference could be resolved under this PhysicsRoot.", this);
            return false;
        }

        motor.BeginBreathBreach(waterSurface);
        IsTrainingBreath = fromTrainingSurface;
        CompletedCycle = false;
        breathed = false;
        phase = fromTrainingSurface ? Phase.FloatingUp : Phase.SwimmingUp;
        phaseTime = 0f;
        return true;
    }

    /// <summary>Finds the nostril reference on the rig.</summary>
    bool ResolveNoseAnchor()
    {
        Transform root = motor.transform;
        MGazeVisual gaze = motor.GetComponentInChildren<MGazeVisual>(true);
        Transform neck = gaze && gaze.motor == motor ? gaze.neck : null;
        noseLocalOffset = Vector3.zero;
        if (nostrils && nostrils != root && nostrils.IsChildOf(root) &&
            (!neck || (nostrils != neck && nostrils.IsChildOf(neck))))
        {
            noseAnchor = nostrils;
            return true;
        }

        if (!neck || !neck.IsChildOf(root)) return false;

        noseAnchor = neck.Find("Bone.005_end");
        if (noseAnchor) return true;

        // If the rig omits the terminal bone, use its local offset from the FBX.
        if (neck.name != "Bone.005") return false;
        noseAnchor = neck;
        noseLocalOffset = new Vector3(0f, 0.00576859f, 0f);
        return true;
    }

    /// <summary>Advances the cycle; returns true while it controls the vertical speed.</summary>
    internal bool UpdateMotion(float dt, out float verticalSpeed)
    {
        verticalSpeed = 0f;
        if (!isActiveAndEnabled) return false;
        if (breatheOnce)
        {
            breatheOnce = false;
            StartBreath();
        }
        if (phase == Phase.Idle) return false;
        if (!noseAnchor)
        {
            ResetBreath();
            return false;
        }

        float surface = waterSurface ? waterSurface.position.y : surfaceHeight;
        float bodyY = motor.Body.position.y;
        // Account for the offset between the interpolated visual pose and physics position.
        float noseY = bodyY + noseAnchor.TransformPoint(noseLocalOffset).y - motor.Body.transform.position.y;
        float depth = surface - noseY;
        float floatDistance = Mathf.Max(0.05f, floatStartDistance);
        phaseTime += dt;

        if (phase == Phase.SwimmingUp && depth <= floatDistance)
            phase = Phase.FloatingUp;
        if (phase == Phase.FloatingUp && depth <= -nostrilClearance * 0.5f)
        {
            phase = Phase.Breathing;
            phaseTime = 0f;
        }

        // Time out the ascent so an obstructed surface releases motor control.
        if (((phase == Phase.SwimmingUp || phase == Phase.FloatingUp) && phaseTime >= 20f) ||
            (phase == Phase.Breathing && phaseTime >= breathSeconds))
        {
            breathed = phase == Phase.Breathing;
            phase = Phase.Diving;
            phaseTime = 0f;
            diveHeight = bodyY - diveDepth;
            divePoseAtStart = PoseWeight;
        }

        if (phase == Phase.Diving || phase == Phase.ReturningToSwim)
            return UpdateDive(bodyY, noseY, surface, out verticalSpeed);

        float poseTarget = 1f;
        if (phase == Phase.SwimmingUp)
        {
            poseTarget = 0f;
            verticalSpeed = SwimUpSpeed;
        }
        else
        {
            if (phase == Phase.FloatingUp)
                poseTarget = Mathf.SmoothStep(0f, 1f, 1f - depth / floatDistance);
            verticalSpeed = Mathf.Clamp((depth + nostrilClearance) * 2f, -0.3f, 0.4f);
        }

        PoseWeight = Mathf.Lerp(PoseWeight, poseTarget, 1f - Mathf.Exp(-5f * dt));
        return true;
    }

    /// <summary>Dive phase: lowers the snout and the body.</summary>
    bool UpdateDive(float bodyY, float noseY, float surface, out float verticalSpeed)
    {
        float diveError = Mathf.Min(motor.GetBreathDiveHeight(diveHeight) - bodyY,
            surface - diveDepth - noseY);
        verticalSpeed = Mathf.Clamp(diveError * 1.6f, -0.38f, 0f);
        if (phase == Phase.Diving)
        {
            float transition = Mathf.Max(0.3f, diveTransitionSeconds);
            diveProgress = Mathf.Clamp01(phaseTime / transition);
            PoseWeight = ReleasePose(0.18f, 0.85f);
            // Lower the snout before the body starts to descend.
            verticalSpeed *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.8f, diveProgress));
            if (diveProgress < 1f || (diveError < -0.05f && phaseTime < transition + 4.5f))
                return true;

            phase = Phase.ReturningToSwim;
            phaseTime = 0f;
            motor.EndBreathBreach();
        }

        if (phaseTime < SwimReturnSeconds) return true;
        bool completed = breathed;
        ResetBreath();
        CompletedCycle = completed;
        return false;
    }

    /// <summary>Pose weight released between two fractions of the dive.</summary>
    float ReleasePose(float start, float end) => divePoseAtStart *
        (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, diveProgress)));

    /// <summary>Cancels the cycle.</summary>
    internal void ResetBreath()
    {
        if (phase != Phase.Idle && motor) motor.EndBreathBreach();
        phase = Phase.Idle;
        PoseWeight = 0f;
        IsTrainingBreath = CompletedCycle = breathed = false;
        breatheOnce = false;
    }

    /// <summary>Cancels the cycle and unbinds from the motor.</summary>
    void OnDisable()
    {
        if (motor) motor.ReleaseBreathVisual(this);
        ResetBreath();
    }
}
