using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// Visual body posture, independent of the physics body: pitches, banks and yaws <see cref="visualPivot"/>
/// from the motor state, bends the torso bone and the rear section, and adds the weight-shift posture used
/// when walking on the bottom.
/// </summary>
public class MBodyVisual : MonoBehaviour
{
    // ── References and local axes ──────────────────────────────────────
    /// <summary>Motor whose velocity and commands drive the posture.</summary>
    public MSwimMotor motor;
    /// <summary>Root of the visual mesh (rotated as a whole) and the torso bone (bent independently).</summary>
    public Transform visualPivot, bodyBone;
    /// <summary>Local yaw and pitch axes of the torso bone.</summary>
    public Vector3 bodyYawAxis = Vector3.up;
    public Vector3 bodyPitchAxis = Vector3.right;
    // ── Whole-body visual pitch ────────────
    /// <summary>Maximum whole-body pitch up and down in degrees.</summary>
    [Header("VisualPivot pitch")]
    [FormerlySerializedAs("maxPitch")]
    [Min(0f)] public float maxPitchUp = 8f;
    [Min(0f)] public float maxPitchDown = 8f;
    /// <summary>Maximum bank in turns (degrees) and posture response (1/s).</summary>
    public float maxBank = 4f, response = 4f;
    /// <summary>Yaw lean into turns and pitch per tail stroke (degrees).</summary>
    public float bodyTurn = 4f, bodyStroke = 2f;
    /// <summary>Pitch added in anticipation of a vertical command, and how much steering is anticipated.</summary>
    [Header("Swimming anticipation")]
    [Range(0f, 4f)] public float verticalAnticipationDegrees = 2f;
    [Range(0f, 1f)] public float steeringAnticipation = 0.3f;
    // ── Independent torso bone pitch ───────────────────
    /// <summary>Torso bone pitch limits, sensitivity to vertical speed and response.</summary>
    [Header("Independent Body Bone pitch")]
    [FormerlySerializedAs("boneMaxPitch")]
    [Min(0f)] public float boneMaxPitchUp = 20f;
    [Min(0f)] public float boneMaxPitchDown = 20f;
    [Min(0f)] public float bonePitchSensitivity = 2f;
    [Min(0f)] public float boneResponse = 4f;
    /// <summary>Inverts the torso bone pitch for rigs with a flipped axis.</summary>
    public bool invertBonePitch = false;
    /// <summary>Optional rear root bone (Bone.012) pitched gently when rising or sinking. Must not also be driven by <see cref="MTailVisual"/>.</summary>
    [Header("Independent rear section (Bone.012)")]
    [Tooltip("Optional rear root. Assign Bone.012 here; its child tail joints can remain in MTailVisual, but this exact bone must not be controlled by both scripts.")]
    public Transform rearBone;
    /// <summary>Rear bone pitch axis, limits, sensitivity, response and inversion.</summary>
    public Vector3 rearPitchAxis = Vector3.right;
    [Min(0f)] public float rearMaxPitchUp = 8f, rearMaxPitchDown = 8f;
    [Min(0f)] public float rearPitchSensitivity = 0.5f;
    [Min(0f)] public float rearResponse = 3f;
    public bool invertRearPitch;
    /// <summary>Bottom posture: resting nose-up pitch, push pitch, and roll/yaw that follow the flipper support.</summary>
    [Header("Bottom posture and weight transfer (visual only)")]
    [Tooltip("Negative pitch raises the front of VisualPivot. Blends in on support, even at rest.")]
    [Range(-10f, 10f)] public float bottomRestPitch = -7f;
    [Range(0f, 3f)] public float bottomPushPitch = 1.2f;
    [Range(0f, 3f)] public float bottomSupportRoll = 0.9f;
    [Range(0f, 2f)] public float bottomSupportYaw = 0.6f;
    /// <summary>Bottom torso: extra lean, flex, sway and phase lag behind the support cycle.</summary>
    [Header("Bottom torso flexibility")]
    [Tooltip("Additional front-up bend in the torso; respects Invert Bone Pitch.")]
    [Range(0f, 5f)] public float bottomTorsoLean = 1.5f;
    [Range(0f, 5f)] public float bottomTorsoFlex = 2.5f;
    [Range(0f, 3f)] public float bottomTorsoSway = 1.2f;
    [Tooltip("Phase lag in radians behind the flipper support cycle.")]
    [Range(0f, 1.5f)] public float bottomTorsoLag = 0.45f;
    /// <summary>Original pose of the visual pivot and torso bone.</summary>
    Quaternion pivotRest, boneRest, rearRest;
    Transform initializedRearBone;
    bool initialized;
    /// <summary>True when this component drives the whole-body posture.</summary>
    internal bool ControlsPosture => initialized && isActiveAndEnabled;
    /// <summary>Validates references and caches the original rotations.</summary>
    void Awake()
    {
        if (!motor || !visualPivot || !bodyBone ||
            bodyBone == visualPivot || visualPivot == motor.transform ||
            motor.transform.IsChildOf(visualPivot) || bodyYawAxis.sqrMagnitude < 0.001f ||
            bodyPitchAxis.sqrMagnitude < 0.001f)
        { Debug.LogError("MBodyVisual: revise referencias/ejes.", this);
          enabled = false; return; }
        foreach (var tail in GetComponents<MTailVisual>())
            if (tail.isActiveAndEnabled && tail.bones != null && System.Array.IndexOf(tail.bones, bodyBone) >= 0)
            {
                if (enabled) Debug.LogWarning("MTailVisual controls the manatee torso and swim posture.", this);
                enabled = false;
                return;
            }
        pivotRest = visualPivot.localRotation;
        boneRest = bodyBone.localRotation;
        if (rearBone)
        {
            bool valid = rearBone != bodyBone && rearBone != visualPivot &&
                rearBone.IsChildOf(visualPivot) &&
                rearPitchAxis.sqrMagnitude >= 0.001f;
            foreach (var tail in motor.GetComponentsInChildren<MTailVisual>(true))
                if (tail.bones != null)
                    foreach (var bone in tail.bones)
                        if (bone == rearBone) valid = false;
            if (valid)
            {
                initializedRearBone = rearBone;
                rearRest = rearBone.localRotation;
            }
            else Debug.LogWarning("MBodyVisual: Rear Bone must be a separate visual bone controlled only by this component. Check its axes and references before entering Play mode. Rear animation is disabled.", this);
        }
        initialized = true;
    }

    /// <summary>Computes visual pitch, roll and yaw each frame.</summary>
    void LateUpdate()
    {
        if (!initialized || !motor || !motor.Body) return;
        MBreathVisual breath = motor.BreathVisual;
        float breathWeight = breath ? breath.PoseWeight : 0f;
        float normalPose = 1f - breathWeight;
        Vector3 v = motor.transform.InverseTransformDirection(
            motor.Body.linearVelocity);
        // Derive pitch from local velocity.
        float rawPitch = -Mathf.Atan2(v.y,
            Mathf.Max(0.2f, Mathf.Abs(v.z))) * Mathf.Rad2Deg;
        // Respond gently to intended motion before velocity builds; actual velocity
        // still supplies the main pose. This does not steer or move the Rigidbody.
        rawPitch -= motor.Smooth.w * verticalAnticipationDegrees;
        float levelBlend = (1f - motor.LandingBlend) * (1f - motor.TakeoffBlend);
        rawPitch *= (1f - motor.BottomBlend) * levelBlend;
        // Ascending (v.y > 0) produces a negative rawPitch.
        float pitch = Mathf.Clamp(rawPitch,
            -Mathf.Max(0f, maxPitchUp), Mathf.Max(0f, maxPitchDown));
        // All secondary movement follows the motor's support phases, not a new clock.
        // Keep the planted posture while idle; only the weight transfer fades on stop.
        float support = motor.BottomBlend * motor.WalkStrength * (1f - motor.TakeoffBlend) * normalPose;
        float push = (motor.LeftWalkWave + motor.RightWalkWave) * support;
        float transfer = (motor.LeftWalkWave - motor.RightWalkWave) * support;
        pitch = Mathf.Clamp(pitch + motor.BottomBlend * bottomRestPitch - push * bottomPushPitch,
            -Mathf.Max(0f, maxPitchUp), Mathf.Max(0f, maxPitchDown));
        if (breath) pitch = Mathf.Lerp(pitch, breath.BodyPitch, breathWeight);
        float swimSteering = Mathf.Lerp(motor.FlipperSteering * motor.FlipperWave,
            motor.Smooth.z, steeringAnticipation);
        float steering = Mathf.Lerp(swimSteering,
            motor.Smooth.z * 0.3f, motor.BottomBlend) * normalPose;
        float t = 1f - Mathf.Exp(-Mathf.Max(0f, response) * Time.deltaTime);
        Quaternion pivot = pivotRest * Quaternion.Euler(
            pitch, transfer * bottomSupportYaw,
            Mathf.Clamp(-steering * maxBank * levelBlend + transfer * bottomSupportRoll,
                -Mathf.Abs(maxBank), Mathf.Abs(maxBank)));
        visualPivot.localRotation = Quaternion.Slerp(
            visualPivot.localRotation, pivot, t);
        // Calculate the bone tilt from the unclamped velocity angle so that
        // VisualPivot limits and response do not limit the bone.
        // Compute torso pitch separately to allow a wider range of movement.
        float boneTilt = Mathf.Clamp(rawPitch *
            Mathf.Max(0f, bonePitchSensitivity),
            -Mathf.Max(0f, boneMaxPitchUp), Mathf.Max(0f, boneMaxPitchDown));
        if (invertBonePitch) boneTilt = -boneTilt;
        float bonePitch = boneTilt + motor.VisualTailWave *
            Mathf.Sin(motor.Phase) * bodyStroke * levelBlend;
        float delayedLeft = MSwimMotor.SupportWave(motor.WalkPhase - bottomTorsoLag);
        float delayedRight = MSwimMotor.SupportWave(motor.WalkPhase + Mathf.PI - bottomTorsoLag);
        // Local skeletal flexion trails the whole-body weight shift. Center the
        // push response so the torso bends and releases, rather than only nodding.
        float torsoPitch = -bottomTorsoLean * motor.BottomBlend +
            (delayedLeft + delayedRight - 0.5f) * bottomTorsoFlex * support;
        bonePitch += invertBonePitch ? -torsoPitch : torsoPitch;
        bonePitch = Mathf.Clamp(bonePitch, -Mathf.Max(0f, boneMaxPitchUp),
            Mathf.Max(0f, boneMaxPitchDown)) * normalPose;
        Quaternion pose = boneRest * Quaternion.AngleAxis(
            Mathf.Clamp(steering * bodyTurn + (delayedLeft - delayedRight) *
                bottomTorsoSway * support, -Mathf.Abs(bodyTurn), Mathf.Abs(bodyTurn)),
            bodyYawAxis.normalized) *
            Quaternion.AngleAxis(bonePitch, bodyPitchAxis.normalized);
        float boneT = 1f - Mathf.Exp(-Mathf.Max(0f, boneResponse) * Time.deltaTime);
        bodyBone.localRotation = Quaternion.Slerp(
            bodyBone.localRotation, pose, boneT);
        if (initializedRearBone)
        {
            // Rear root only follows ascent/descent, with no gait or stroke motion.
            float rearWeight = breath ? 1f - breath.TailPoseWeight : 1f;
            float rearPitch = rawPitch * Mathf.Max(0f, rearPitchSensitivity) * rearWeight;
            if (invertRearPitch) rearPitch = -rearPitch;
            rearPitch = Mathf.Clamp(rearPitch, -Mathf.Max(0f, rearMaxPitchUp), Mathf.Max(0f, rearMaxPitchDown));
            Quaternion rearPose = rearRest * Quaternion.AngleAxis(rearPitch, rearPitchAxis.normalized);
            initializedRearBone.localRotation = Quaternion.Slerp(initializedRearBone.localRotation, rearPose,
                1f - Mathf.Exp(-Mathf.Max(0f, rearResponse) * Time.deltaTime));
        }
    }

    /// <summary>Restores the original rotations of visualPivot and bodyBone.</summary>
    void OnDisable()
    {
        if (!initialized) return;
        if (visualPivot) visualPivot.localRotation = pivotRest;
        if (bodyBone) bodyBone.localRotation = boneRest;
        if (initializedRearBone) initializedRearBone.localRotation = rearRest;
    }
}
