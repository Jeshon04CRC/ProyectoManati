using UnityEngine;

/// <summary>
/// Tail undulation: propagates the motor's tail wave along the body and tail bones (base to tip) with
/// increasing amplitude and phase lag. Also adds vertical bend, turn follow-through, bottom-walking sway and
/// occasional visual flipper pushes; drives the swim posture when <see cref="MBodyVisual"/> is disabled.
/// </summary>
[DefaultExecutionOrder(-10)]
public class MTailVisual : MonoBehaviour
{
    /// <summary>Motor that provides the tail wave.</summary>
    public MSwimMotor motor;
    /// <summary>Body/tail bones ordered from base to tip.</summary>
    public Transform[] bones = new Transform[3];
    /// <summary>Bend axis of each bone, in that bone's local space.</summary>
    public Vector3[] axes =
    {
        Vector3.right,
        Vector3.right,
        Vector3.right
    };
    /// <summary>Maximum bend (degrees) of each bone.</summary>
    public float[] degrees = { 4f, 8f, 14f };
    /// <summary>Phase lag (cycles) of each bone behind the base.</summary>
    public float[] phaseOffsets = { 0f, 0.12f, 0.24f };
    /// <summary>Smoothing response (1/s).</summary>
    public float response = 10f;
    /// <summary>Vertical tail bend while cruising and while accelerating (degrees).</summary>
    [Header("Vertical bend while swimming")]
    [SerializeField, Min(0f)] float cruiseTailPitch = 22f;
    [SerializeField, Min(0f)] float accelerationTailPitch = 34f;
    /// <summary>Visual root used for the fallback swim posture.</summary>
    [Header("Swim posture when MBodyVisual is disabled")]
    [SerializeField] Transform visualPivot;
    /// <summary>Fallback posture limits (degrees) and response.</summary>
    [SerializeField, Min(0f)] float swimPitchUp = 15f;
    [SerializeField, Min(0f)] float swimPitchDown = 10f;
    [SerializeField, Min(0f)] float swimTurn = 5f;
    [SerializeField, Min(0f)] float swimBank = 5f;
    [SerializeField, Min(0.1f)] float postureResponse = 4f;
    /// <summary>Fraction of the wave applied to bones in front of the rear section.</summary>
    [SerializeField, Range(0f, 1f)] float forebodyWaveScale = 0.25f;
    /// <summary>Bend of each bone during bottom support (degrees).</summary>
    [Header("Undulation during bottom walking")]
    [Tooltip("Bend of each bone during support, in degrees.")]
    [Range(0f, 2f)] public float bottomFollowDegrees = 0.8f;
    /// <summary>Sideways bend as flipper support alternates (degrees).</summary>
    [Tooltip("Sideways bend as flipper support alternates.")]
    [SerializeField, Range(0f, 2f)] float bottomSwayDegrees = 0.8f;
    /// <summary>Phase lag of the bottom bend behind the support cycle, and extra lag per segment.</summary>
    [Range(0f, 1.5f)] public float bottomFollowLag = 0.7f;
    [Range(0f, 0.5f)] public float bottomSegmentLag = 0.18f;
    /// <summary>How much the tail tip follows turns, plus a slow random yaw (degrees, bones, speed).</summary>
    [Header("Tail turn")]
    [Tooltip("How much the tail tip follows turns around the motor's Y axis.")]
    [SerializeField, Range(0f, 12f)] float tailSteeringDegrees = 5f;
    [SerializeField, Range(0f, 10f)] float tailYawDegrees = 3f;
    [SerializeField, Min(1)] int tailYawBoneCount = 2;
    [SerializeField, Min(0.01f)] float tailYawSpeed = 0.6f;
    /// <summary>Occasional visual flipper pushes: amplitude, duration and random interval.</summary>
    [Header("Random visual flipper strokes")]
    [SerializeField, Min(0f)] float flipperPushDegrees = 18f;
    [SerializeField, Min(0.1f)] float flipperPushDuration = 0.7f;
    [SerializeField] Vector2 flipperPushInterval = new Vector2(3f, 7f);
    /// <summary>The original local pose is the animation reference.</summary>
    Quaternion[] rest;
    Quaternion[] waveOffsets;
    float[] swimAngles;
    Vector3[] yawAxes, bottomPitchAxes;
    bool[] forebodyBones;
    Quaternion pivotRest;
    MBodyVisual bodyVisual;
    MGazeVisual gazeVisual;
    bool initialized;
    System.Random visualRandom;
    float tailYawSeed;
    double nextFlipperPush;
    int rearBoneCount;

    /// <summary>True when this component drives the fallback swim posture.</summary>
    internal bool DrivesPosture => initialized && isActiveAndEnabled && visualPivot &&
        (!bodyVisual || !bodyVisual.ControlsPosture);

    /// <summary>Rotation offset applied to <paramref name="bone"/> this frame (used by other visuals).</summary>
    internal Quaternion WaveOffset(Transform bone)
    {
        if (!initialized || !isActiveAndEnabled) return Quaternion.identity;
        int index = System.Array.IndexOf(bones, bone);
        return index >= 0 ? waveOffsets[index] : Quaternion.identity;
    }

    /// <summary>Validates the arrays and caches each bone's original rotation.</summary>
    void Awake()
    {
        int n = bones == null ? 0 : bones.Length;
        if (!motor ||
            n == 0 ||
            axes == null || degrees == null || phaseOffsets == null || axes.Length != n ||
            degrees.Length != n ||
            phaseOffsets.Length != n)
        {
            Debug.LogError("MTailVisual: revise arrays.", this);
            enabled = false;
            return;
        }
        bodyVisual = GetComponent<MBodyVisual>();
        gazeVisual = GetComponent<MGazeVisual>();
        if (!visualPivot && bodyVisual) visualPivot = bodyVisual.visualPivot;
        if (visualPivot && visualPivot != motor.transform && visualPivot.IsChildOf(motor.transform))
            pivotRest = visualPivot.localRotation;
        else
            visualPivot = null;

        rest = new Quaternion[n];
        waveOffsets = new Quaternion[n];
        swimAngles = new float[n];
        yawAxes = new Vector3[n];
        bottomPitchAxes = new Vector3[n];
        forebodyBones = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (!bones[i] || axes[i].sqrMagnitude < 0.001f)
            {
                enabled = false;
                return;
            }
            rest[i] = bones[i].localRotation;
            waveOffsets[i] = Quaternion.identity;
            yawAxes[i] = bones[i].InverseTransformDirection(motor.transform.up);
            bottomPitchAxes[i] = bones[i].InverseTransformDirection(motor.transform.right);
            forebodyBones[i] = (bodyVisual && bones[i] == bodyVisual.bodyBone) ||
                (gazeVisual && (bones[i] == gazeVisual.neck || bones[i] == gazeVisual.head));
            if (!forebodyBones[i]) rearBoneCount++;
            for (int j = 0; j < i; j++)
                if (bones[i] == bones[j]) { enabled = false; return; }
        }
        // Visual stroke variation uses its own sequence, independent of training.
        visualRandom = new System.Random(System.Guid.NewGuid().GetHashCode());
        tailYawSeed = (float)visualRandom.NextDouble() * 1000f;
        initialized = true;
    }

    /// <summary>Schedules the first visual flipper push.</summary>
    void OnEnable()
    {
        if (initialized) ScheduleFlipperPush(Time.timeAsDouble);
    }

    /// <summary>Schedules the next visual flipper push.</summary>
    void ScheduleFlipperPush(double time)
    {
        float min = Mathf.Max(0.1f, flipperPushInterval.x);
        float max = Mathf.Max(min, flipperPushInterval.y);
        nextFlipperPush = time + Mathf.Lerp(min, max, (float)visualRandom.NextDouble());
    }

    /// <summary>0..1 envelope of the visual flipper push at <paramref name="time"/>.</summary>
    internal float SampleFlipperPush(double time)
    {
        if (!initialized || !isActiveAndEnabled || flipperPushDegrees <= 0f || time < nextFlipperPush)
            return 0f;

        float phase = (float)((time - nextFlipperPush) / Mathf.Max(0.1f, flipperPushDuration));
        if (phase >= 1f)
        {
            ScheduleFlipperPush(time);
            return 0f;
        }

        // Use a short backward push and a slower return to the normal pose.
        const float peak = 0.3f;
        float envelope = phase < peak
            ? Mathf.SmoothStep(0f, 1f, phase / peak)
            : Mathf.SmoothStep(1f, 0f, (phase - peak) / (1f - peak));
        return flipperPushDegrees * envelope;
    }

    /// <summary>Applies tail motion after the physics step.</summary>
    void LateUpdate()
    {
        if (!initialized || !motor) return;
        MBreathVisual breath = motor.BreathVisual;
        float tailWeight = breath ? breath.TailPoseWeight : 0f;
        float normalPose = 1f - tailWeight;
        float tailPitch = breath ? breath.TailPitch * tailWeight / Mathf.Max(1, rearBoneCount) : 0f;
        float afterTakeoff = 1f - motor.TakeoffBlend;
        float walk = motor.BottomBlend * motor.WalkStrength * afterTakeoff * normalPose;
        if (DrivesPosture && motor.Body) UpdatePosture(Time.deltaTime, walk, breath);
        float t = 1f - Mathf.Exp(
            -Mathf.Max(0.1f, response) * Time.deltaTime
        );
        float swimStroke = motor.SwimStrokeBlend * normalPose;
        float yawNoise = Mathf.Clamp01(Mathf.PerlinNoise((float)(Time.timeAsDouble * tailYawSpeed), tailYawSeed));
        float tipYaw = Mathf.Lerp(-tailYawDegrees, tailYawDegrees, yawNoise) * swimStroke;
        // The tail extends backward, so the opposite sign moves its tip into the turn.
        float steeringYaw = -motor.Smooth.z * tailSteeringDegrees * swimStroke;
        float frontWaveScale = forebodyWaveScale * (1f - motor.LandingBlend);
        float followPhase = motor.WalkPhase - bottomFollowLag;
        int yawBones = Mathf.Clamp(tailYawBoneCount, 1, bones.Length);
        int firstYawBone = bones.Length - yawBones;
        float burst = motor.TailBurstAllowance *
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 0.95f, motor.Smooth.x));
        float pitchLimit = Mathf.Lerp(cruiseTailPitch, accelerationTailPitch, burst);
        float wave = motor.VisualTailWave * normalPose * Mathf.Lerp(0.65f, 1f, burst);
        float rearPitchSum = 0f;
        for (int i = 0; i < bones.Length; i++)
        {
            // Delay phase per segment so the bend travels toward the tip.
            swimAngles[i] = Mathf.Clamp(degrees[i], -20f, 20f) * wave *
                Mathf.Sin(motor.Phase - phaseOffsets[i]);
            if (!forebodyBones[i]) rearPitchSum += Mathf.Abs(swimAngles[i]);
        }
        // Clamp cumulative angles to preserve the wave across parented bones.
        float rearScale = Mathf.Clamp01(pitchLimit / Mathf.Max(0.001f, rearPitchSum));
        for (int i = 0; i < bones.Length; i++)
        {
            float angle = swimAngles[i] * (forebodyBones[i] ? frontWaveScale : rearScale);
            Quaternion bend = Quaternion.AngleAxis(angle, axes[i].normalized);
            if (tailPitch != 0f && !forebodyBones[i])
                bend = Quaternion.AngleAxis(tailPitch, bottomPitchAxes[i]) * bend;
            if (walk > 0f)
            {
                // Add a short delay to each joint toward the tail to follow the support stroke.
                float phase = followPhase - i * bottomSegmentLag;
                float left = MSwimMotor.SupportWave(phase);
                float right = MSwimMotor.SupportWave(phase + Mathf.PI);
                float follow = walk * (1f - 0.5f * i / Mathf.Max(1, bones.Length - 1));
                float pitch = (1f - 2f * (left + right)) * bottomFollowDegrees * follow;
                float yaw = (left - right) * bottomSwayDegrees * follow;
                bend = Quaternion.AngleAxis(yaw, yawAxes[i]) *
                    Quaternion.AngleAxis(pitch, bottomPitchAxes[i]) * bend;
            }
            if (i >= firstYawBone)
            {
                float weight = (i - firstYawBone + 1f) / yawBones;
                bend = Quaternion.AngleAxis(steeringYaw * weight, yawAxes[i]) *
                    Quaternion.AngleAxis(tipYaw * weight, Vector3.up) * bend;
            }
            waveOffsets[i] = Quaternion.Slerp(waveOffsets[i], bend, t);
            if (!gazeVisual || !gazeVisual.ControlsBone(bones[i]))
                bones[i].localRotation = rest[i] * waveOffsets[i];
        }
    }

    /// <summary>Fallback whole-body posture when MBodyVisual is disabled.</summary>
    void UpdatePosture(float deltaTime, float walk, MBreathVisual breath)
    {
        // The neck anticipates raw input while the body follows smoothed input and inertia.
        float verticalSpeed = Vector3.Dot(motor.Body.linearVelocity, motor.transform.up);
        float vertical = Mathf.Lerp(motor.Smooth.w, Mathf.Clamp(verticalSpeed / 0.6f, -1f, 1f), 0.2f);
        float levelBlend = 1f - motor.LandingBlend;
        float pitch = -vertical * (vertical >= 0f ? swimPitchUp : swimPitchDown) * levelBlend;
        float swimBlend = 1f - motor.BottomBlend;
        float bottomPitch = bodyVisual ? bodyVisual.bottomRestPitch : 0f;
        float pushPitch = bodyVisual ? bodyVisual.bottomPushPitch : 1.2f;
        float supportRoll = bodyVisual ? bodyVisual.bottomSupportRoll : 0.9f;
        float push = (motor.LeftWalkWave + motor.RightWalkWave) * walk;
        float transfer = (motor.LeftWalkWave - motor.RightWalkWave) * walk;
        float bodyPitch = Mathf.Lerp(bottomPitch, pitch, swimBlend) - push * pushPitch;
        float lift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.02f, 0.4f, verticalSpeed));
        bodyPitch = Mathf.Lerp(bodyPitch, Mathf.Lerp(bottomPitch, -7f, lift), motor.TakeoffBlend);
        float breathWeight = breath ? breath.PoseWeight : 0f;
        if (breath) bodyPitch = Mathf.Lerp(bodyPitch, breath.BodyPitch, breathWeight);
        float steering = motor.Smooth.z * swimBlend * (1f - breathWeight);
        Quaternion pose = pivotRest * Quaternion.Euler(bodyPitch, steering * swimTurn,
            transfer * supportRoll - steering * swimBank * levelBlend * (1f - motor.TakeoffBlend));
        float t = 1f - Mathf.Exp(-postureResponse * deltaTime);
        visualPivot.localRotation = Quaternion.Slerp(visualPivot.localRotation, pose, t);
    }

    /// <summary>Restores the rig pose when the controller is disabled.</summary>
    void OnDisable()
    {
        if (!initialized)
        {
            return;
        }
        if (rest == null)
        {
            return;
        }
        if (visualPivot && (!bodyVisual || !bodyVisual.ControlsPosture))
            visualPivot.localRotation = pivotRest;
        for (int i = 0; i < bones.Length; i++)
        {
            waveOffsets[i] = Quaternion.identity;
            if (bones[i] && (!gazeVisual || !gazeVisual.ControlsBone(bones[i])))
            {
                bones[i].localRotation = rest[i];
            }
        }
    }
}
