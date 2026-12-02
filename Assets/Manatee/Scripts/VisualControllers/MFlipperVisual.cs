using UnityEngine;

/// <summary>
/// Flipper animation: steering and vertical strokes while swimming, paired thrust, planted support poses and
/// alternating steps while walking on the bottom, the takeoff push and the breathing pose.
/// </summary>
public class MFlipperVisual : MonoBehaviour
{
    // ── Flipper bones and axes ──────────────────────────────────────
    /// <summary>Motor whose flipper strokes drive the bones.</summary>
    public MSwimMotor motor;
    /// <summary>Base and tip bones of each flipper. Left/right always mean the animal's own sides.</summary>
    public Transform leftCenter, leftTip, rightCenter, rightTip;
    /// <summary>Stroke axis of each bone in its local space.</summary>
    public Vector3 leftCenterAxis = Vector3.forward;
    public Vector3 leftTipAxis = Vector3.forward;
    public Vector3 rightCenterAxis = Vector3.back;
    public Vector3 rightTipAxis = Vector3.back;
    /// <summary>Active and opposite flipper amplitudes during a turn.</summary>
    public float activeCenter = 18f, activeTip = 10f;
    public float passiveCenter = 4f, passiveTip = 3f;
    /// <summary>Extra stroke amplitude for two-flipper thrust.</summary>
    public float pairCenter = 12f, pairTip = 8f;
    /// <summary>Visual component of a vertical command.</summary>
    public float verticalCenter = 8f, verticalTip = 4f;
    /// <summary>Smoothing response (1/s).</summary>
    public float response = 7f;
    /// <summary>Walking stroke axes of each bone.</summary>
    [Header("Bottom support (visual only)")]
    public Vector3 leftWalkCenterAxis = Vector3.forward;
    public Vector3 leftWalkTipAxis = Vector3.forward;
    public Vector3 rightWalkCenterAxis = Vector3.back, rightWalkTipAxis = Vector3.back;
    /// <summary>Walking stroke amplitudes (degrees) and response.</summary>
    public float walkCenterDegrees = 20f, walkTipDegrees = 10f, walkResponse = 8f;
    /// <summary>Absolute limits (degrees) of the base and tip rotation.</summary>
    public float centerLimit = 30f, tipLimit = 18f;
    /// <summary>Fraction of the planted pose reached before touching the floor.</summary>
    [Header("Visual transition into bottom support")]
    [Tooltip("Fraction of the planted pose reached before floor contact.")]
    [SerializeField, Range(0f, 1f)] float landingPreparation = 0.68f;
    /// <summary>Timing (s) of landing preparation, planting and lifting.</summary>
    [SerializeField, Min(0.05f)] float landingPreparationTime = 0.38f;
    [SerializeField, Min(0.05f)] float plantSmoothTime = 0.4f;
    [SerializeField, Min(0.05f)] float liftSmoothTime = 0.48f;
    /// <summary>Amplitude (degrees) of the takeoff push.</summary>
    [Header("Takeoff stroke")]
    [SerializeField, Min(0f)] float takeoffCenterDegrees = 14f;
    [SerializeField, Min(0f)] float takeoffTipDegrees = 6f;
    /// <summary>Planted resting pose of each bone (local Euler degrees relative to the bind pose).</summary>
    [Header("Bottom resting pose (local degrees relative to bind pose)")]
    [Tooltip("Independent offsets: imported left/right bone frames may differ.")]
    public Vector3 leftBottomCenterRotation = new Vector3(0f, -10f, 6f);
    public Vector3 rightBottomCenterRotation = new Vector3(0f, 10f, -6f);
    public Vector3 leftBottomTipRotation = new Vector3(0f, -5f, 4f);
    public Vector3 rightBottomTipRotation = new Vector3(0f, 5f, -4f);
    /// <summary>Axes and amplitude of the recovery fold between steps.</summary>
    [Header("Bottom recovery fold")]
    public Vector3 leftRecoveryAxis = Vector3.up;
    public Vector3 rightRecoveryAxis = Vector3.down;
    [Range(0f, 15f)] public float recoveryFoldDegrees = 8f;
    /// <summary>Original local rotations of the left and right flipper bases and tips.</summary>
    Quaternion lc, lt, rc, rt;
    Vector3 leftTakeoffCenterAxis, rightTakeoffCenterAxis, leftTakeoffTipAxis, rightTakeoffTipAxis;
    float supportBlend, supportBlendVelocity;
    MTailVisual tailVisual;
    bool initialized;
    /// <summary>Validates the four bone references and their axes, and checks for duplicates.</summary>
    void Awake()
    {
        Transform[] b = { leftCenter, leftTip, rightCenter, rightTip };
        Vector3[] a = { leftCenterAxis, leftTipAxis,
            rightCenterAxis, rightTipAxis };
        for (int i = 0; i < b.Length; i++)
        {
            if (!motor || !b[i] || a[i].sqrMagnitude < 0.001f)
            { enabled = false; return; }
            for (int j = 0; j < i; j++)
                if (b[i] == b[j]) { enabled = false; return; }
        }
        lc = leftCenter.localRotation; lt = leftTip.localRotation;
        rc = rightCenter.localRotation; rt = rightTip.localRotation;
        Vector3 forward = motor.transform.forward;
        leftTakeoffCenterAxis = leftCenter.InverseTransformDirection(forward);
        rightTakeoffCenterAxis = rightCenter.InverseTransformDirection(-forward);
        leftTakeoffTipAxis = leftTip.InverseTransformDirection(forward);
        rightTakeoffTipAxis = rightTip.InverseTransformDirection(-forward);
        tailVisual = GetComponent<MTailVisual>();
        initialized = true;
    }

    /// <summary>Blends the four flipper bones for steering, assisted thrust and ascent.</summary>
    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (!initialized || !motor || dt <= 0f) return;
        MBreathVisual breath = motor.BreathVisual;
        float breathWeight = breath ? breath.FlipperPoseWeight : 0f;
        float normalPose = 1f - breathWeight;
        if (breath && breath.IsTrainingBreath) normalPose *= breath.SwimReturnBlend;
        float takeoff = motor.TakeoffFlipperWave;
        float launchBlend = motor.TakeoffBlend * normalPose;
        float drop = breath ? breath.FlipperDrop * breathWeight : 0f;
        float centerDrop = takeoff * takeoffCenterDegrees;
        float tipDrop = takeoff * takeoffTipDegrees;
        float afterTakeoff = 1f - motor.TakeoffBlend;
        float preparation = Mathf.SmoothStep(0f, landingPreparation, motor.LandingBlend) * afterTakeoff * normalPose;
        float supportTarget = motor.IsBottomWalking ? 1f : preparation;
        float smoothTime = motor.IsBottomWalking ? plantSmoothTime : preparation > supportBlend ?
            landingPreparationTime : liftSmoothTime;
        supportBlend = Mathf.SmoothDamp(supportBlend, supportTarget,
            ref supportBlendVelocity, smoothTime, Mathf.Infinity, dt);
        // Lower the shoulder first when planting and release the tip first at takeoff.
        float tipBlend = supportBlend * Mathf.Lerp(0.7f, 1f, supportBlend);
        // Combine steering, two-flipper thrust and vertical movement with the stroke envelope.
        float s = motor.FlipperSteering;
        float turn = Mathf.Abs(s);
        float left = turn * (s < 0f ? activeCenter : passiveCenter);
        float right = turn * (s > 0f ? activeCenter : passiveCenter);
        float leftEnd = turn * (s < 0f ? activeTip : passiveTip);
        float rightEnd = turn * (s > 0f ? activeTip : passiveTip);
        float pair = motor.FlipperPair;
        float vertical = motor.FlipperVertical;
        float wave = motor.FlipperWave * afterTakeoff * normalPose;
        float push = tailVisual ? tailVisual.SampleFlipperPush(Time.timeAsDouble) : 0f;
        push *= motor.SwimStrokeBlend * normalPose;
        float t = 1f - Mathf.Exp(-Mathf.Max(0f,
            Mathf.Lerp(response, walkResponse, supportBlend)) * dt);
        float walk = motor.WalkStrength * supportBlend * afterTakeoff * normalPose;
        float leftRecovery = RecoveryWave(motor.WalkPhase) * walk * recoveryFoldDegrees;
        float rightRecovery = RecoveryWave(motor.WalkPhase + Mathf.PI) * walk * recoveryFoldDegrees;
        Apply(leftCenter, lc, leftCenterAxis,
            wave * (left + pair * pairCenter + vertical * verticalCenter) - push,
            leftWalkCenterAxis, ReachPush(motor.WalkPhase) * walkCenterDegrees * walk - push,
            leftBottomCenterRotation, supportBlend, leftRecoveryAxis, leftRecovery,
            leftTakeoffCenterAxis, centerDrop, launchBlend, drop, centerLimit, t);
        Apply(rightCenter, rc, rightCenterAxis,
            wave * (right + pair * pairCenter + vertical * verticalCenter) - push,
            rightWalkCenterAxis, ReachPush(motor.WalkPhase + Mathf.PI) * walkCenterDegrees * walk - push,
            rightBottomCenterRotation, supportBlend, rightRecoveryAxis, rightRecovery,
            rightTakeoffCenterAxis, centerDrop, launchBlend, drop, centerLimit, t);
        Apply(leftTip, lt, leftTipAxis,
            wave * (leftEnd + pair * pairTip + vertical * verticalTip),
            leftWalkTipAxis, motor.LeftWalkWave * walkTipDegrees * walk,
            leftBottomTipRotation, tipBlend, leftRecoveryAxis, leftRecovery * 0.5f,
            leftTakeoffTipAxis, tipDrop, launchBlend, drop * 0.45f, tipLimit, t);
        Apply(rightTip, rt, rightTipAxis,
            wave * (rightEnd + pair * pairTip + vertical * verticalTip),
            rightWalkTipAxis, motor.RightWalkWave * walkTipDegrees * walk,
            rightBottomTipRotation, tipBlend, rightRecoveryAxis, rightRecovery * 0.5f,
            rightTakeoffTipAxis, tipDrop, launchBlend, drop * 0.45f, tipLimit, t);
    }

    /// <summary>Recovery (lift) envelope of a step at <paramref name="phase"/>.</summary>
    public static float RecoveryWave(float phase)
    {
        // Recovery crosses the cycle boundary; stay planted throughout the push.
        float u = Mathf.Repeat(phase / (2f * Mathf.PI) - 0.7f, 1f);
        if (u >= 0.5f) return 0f;
        float s = Mathf.Sin(Mathf.PI * u / 0.5f);
        return s * s;
    }

    /// <summary>Reach-and-push envelope of a step at <paramref name="phase"/>.</summary>
    public static float ReachPush(float phase)
    {
        float u = Mathf.Repeat(phase / (2f * Mathf.PI), 1f);
        // Reach, plant, backwards push, then lifted recovery. Continuous at wrap.
        if (u < 0.2f) return Mathf.SmoothStep(0f, 1f, u / 0.2f);
        if (u < 0.7f) return Mathf.SmoothStep(1f, -1f, (u - 0.2f) / 0.5f);
        return Mathf.SmoothStep(-1f, 0f, (u - 0.7f) / 0.3f);
    }

    /// <summary>Blends a bone toward a rotation relative to its original pose.</summary>
    static void Apply(Transform bone, Quaternion rest,
        Vector3 axis, float angle, Vector3 walkAxis, float walkAngle,
        Vector3 bottomRotation, float bottomBlend, Vector3 recoveryAxis,
        float recoveryAngle, Vector3 liftAxis, float liftAngle, float launchBlend, float breathAngle, float limit, float t)
    {
        Quaternion swim = Quaternion.AngleAxis(angle, axis.normalized);
        Quaternion support = Quaternion.Euler(bottomRotation) *
            Quaternion.AngleAxis(recoveryAngle, recoveryAxis.normalized) *
            Quaternion.AngleAxis(walkAngle, walkAxis.normalized);
        // Clamp each pose before blending so the transition can leave the angular limit
        // even when the planted rotation is large.
        float maxAngle = Mathf.Max(0f, limit);
        swim = Quaternion.RotateTowards(Quaternion.identity, swim, maxAngle);
        support = Quaternion.RotateTowards(Quaternion.identity, support, maxAngle);
        Quaternion gait = Quaternion.Slerp(swim, support, bottomBlend);
        // Blend from walking into the takeoff stroke.
        Quaternion lift = Quaternion.AngleAxis(liftAngle, liftAxis);
        Quaternion offset = Quaternion.AngleAxis(breathAngle, liftAxis) * Quaternion.Slerp(gait, lift, launchBlend);
        Quaternion pose = rest * Quaternion.RotateTowards(Quaternion.identity, offset, maxAngle);
        bone.localRotation = Quaternion.Slerp(bone.localRotation, pose, t);
    }

    /// <summary>Restores the pose of both flippers when the component is disabled.</summary>
    void OnDisable()
    {
        if (!initialized) return;
        supportBlend = supportBlendVelocity = 0f;
        if (leftCenter) leftCenter.localRotation = lc;
        if (leftTip) leftTip.localRotation = lt;
        if (rightCenter) rightCenter.localRotation = rc;
        if (rightTip) rightTip.localRotation = rt;
    }
}
