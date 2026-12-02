using UnityEngine;

/// <summary>
/// Neck and head rig: splits a smoothed, clamped gaze rotation between the neck and the head. Follows turns
/// while swimming, can look at <see cref="lookTarget"/>, and applies the learned head angles when bound to a
/// <see cref="MHeadGazeController"/>.
/// </summary>
public class MGazeVisual : MonoBehaviour
{
    // ── Motor, rig references and optional target ───────────────────
    /// <summary>Motor whose steering the gaze anticipates.</summary>
    public MSwimMotor motor;
    /// <summary>Neck bone (receives the larger share of the rotation).</summary>
    public Transform neck;
    /// <summary>Optional head bone (receives <see cref="headShare"/>).</summary>
    public Transform head;
    /// <summary>Optional object to look at while resting.</summary>
    public Transform lookTarget;
    /// <summary>Local yaw and pitch axes of the neck and head bones.</summary>
    public Vector3 neckYawAxis = Vector3.up;
    public Vector3 neckPitchAxis = Vector3.right;
    public Vector3 headYawAxis = Vector3.up;
    public Vector3 headPitchAxis = Vector3.right;
    /// <summary>Gaze angle limits in degrees.</summary>
    public float totalYawLimit = 6f;
    public float totalPitchLimit = 4f;
    /// <summary>Smoothing time (s) of the gaze angles.</summary>
    public float smoothTime = 0.3f;
    // Fraction of the total rotation applied to the head. The neck applies the rest.
    /// <summary>Fraction of the total rotation applied to the head; the neck applies the rest.</summary>
    [Range(0f, 1f)]
    public float headShare = 0.35f;
    /// <summary>State used to restore the pose and filter movement.</summary>
    Quaternion neckRest;
    Quaternion headRest;
    float yaw;
    float pitch;
    float yawVelocity;
    float pitchVelocity;
    bool initialized;
    MTailVisual tailVisual;
    /// <summary>Optional policy owns only the visual offsets. The locomotion rig keeps its original LateUpdate path in every scene without an attention agent.</summary>
    MHeadGazeController attention;
    Vector2 walkLook;
    float walkLookWeight;

    /// <summary>Look-around angles and weight used while walking on the bottom.</summary>
    internal void SetWalkLook(Vector2 angles, float weight)
    {
        walkLook = angles;
        walkLookWeight = weight;
    }

    /// <summary>True when <paramref name="bone"/> is the neck or head driven by this rig.</summary>
    internal bool ControlsBone(Transform bone) => initialized && isActiveAndEnabled &&
        (bone == neck || bone == head);

    /// <summary>Gives control of the bones to a learned gaze controller.</summary>
    public void BindAttention(MHeadGazeController owner)
    {
        if (attention && attention != owner)
            throw new System.InvalidOperationException("Two attention agents share a gaze rig.");
        attention = owner;
    }

    /// <summary>Returns control of the bones from <paramref name="owner"/>.</summary>
    public void ReleaseAttention(MHeadGazeController owner)
    {
        if (attention == owner) attention = null;
    }

    /// <summary>Applies the learned head angles to the neck and head bones.</summary>
    public void UpdateAttentionBones()
    {
        if (!initialized || !attention || !motor) return;
        // Split one rotation in a common calibrated frame. The FBX's local
        // Y/Z axes and the neck parent's animated orientation can differ.
        Vector2 angles = Vector2.Lerp(attention.Angles, walkLook, walkLookWeight);
        Quaternion frame = attention.NeutralFrame;
        MBreathVisual breath = motor.BreathVisual;
        float breathWeight = breath ? breath.HeadPoseWeight : 0f;
        float targetPitch = breath ? Mathf.Lerp(-angles.y, breath.HeadPitch, breathWeight) : -angles.y;
        Quaternion offset = Quaternion.Euler(targetPitch, angles.x * (1f - breathWeight), 0f);
        float share = head ? Mathf.Clamp01(headShare) : 0f;
        Quaternion neckFrame = Quaternion.Inverse(neck.parent.rotation * neckRest) * frame;
        neck.localRotation = neckRest * neckFrame *
            Quaternion.Slerp(Quaternion.identity, offset, 1f - share) * Quaternion.Inverse(neckFrame);
        if (head)
        {
            Quaternion headFrame = Quaternion.Inverse(head.parent.rotation * headRest) * frame;
            head.localRotation = headRest * headFrame *
                Quaternion.Slerp(Quaternion.identity, offset, share) * Quaternion.Inverse(headFrame);
        }
    }
    /// <summary>Validates references and axes and caches the rest pose.</summary>
    void Awake()
    {
        if (!motor ||
            !neck ||
            head == neck ||
            neckYawAxis.sqrMagnitude < 0.001f ||
            neckPitchAxis.sqrMagnitude < 0.001f ||
            (head &&
             (headYawAxis.sqrMagnitude < 0.001f ||
              headPitchAxis.sqrMagnitude < 0.001f)))
        {
            Debug.LogError(
                "MGazeVisual: revise referencias/ejes.",
                this
            );
            enabled = false;
            return;
        }
        neckRest = neck.localRotation;
        if (head)
        {
            headRest = head.localRotation;
        }
        tailVisual = GetComponent<MTailVisual>();
        initialized = true;
    }

    /// <summary>Follows navigation during a turn and can track lookTarget while resting.</summary>
    void LateUpdate()
    {
        if (!initialized || !motor || !neck) return;
        if (attention && attention.isActiveAndEnabled)
        {
            UpdateAttentionBones();
            return;
        }
        bool followsPosture = tailVisual && tailVisual.DrivesPosture;
        bool breathing = motor.BreathVisual && motor.BreathVisual.IsRunning;
        Vector4 command = followsPosture && !breathing ? motor.Request : motor.Smooth;
        float y = command.z * totalYawLimit;
        float p = -command.w * totalPitchLimit;
        // Navigation takes priority over gaze during a turn or depth change.
        if (lookTarget && Mathf.Abs(command.z) < 0.08f &&
            (!followsPosture || Mathf.Abs(command.w) < 0.08f))
        {
            Transform anchor = head ? head : neck;
            Vector3 d = motor.transform.InverseTransformDirection(
                lookTarget.position - anchor.position
            );
            if (d.sqrMagnitude > 0.001f)
            {
                y = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                p = -Mathf.Atan2(
                    d.y,
                    Mathf.Sqrt(d.x * d.x + d.z * d.z)
                ) * Mathf.Rad2Deg;
            }
        }
        // Clamp and smooth gaze before distributing it across the bones.
        y = Mathf.Clamp(y, -totalYawLimit, totalYawLimit);
        p = Mathf.Clamp(p, -totalPitchLimit, totalPitchLimit) *
            (1f - motor.LandingBlend) * (1f - motor.TakeoffBlend);
        float gazeSmoothTime = followsPosture ? Mathf.Min(smoothTime, 0.16f) : smoothTime;
        yaw = Mathf.SmoothDampAngle(
            yaw,
            y,
            ref yawVelocity,
            gazeSmoothTime
        );
        pitch = Mathf.SmoothDampAngle(
            pitch,
            p,
            ref pitchVelocity,
            gazeSmoothTime
        );
        float share = head ? Mathf.Clamp01(headShare) : 0f;
        neck.localRotation = Pose(
            neck, neckRest,
            neckYawAxis,
            neckPitchAxis,
            1f - share, followsPosture
        );
        if (head)
        {
            head.localRotation = Pose(
                head, headRest,
                headYawAxis,
                headPitchAxis,
                share, followsPosture
            );
        }
    }

    /// <summary>Builds a relative pose using a fraction of the full rotation.</summary>
    Quaternion Pose(
        Transform bone, Quaternion rest,
        Vector3 y,
        Vector3 p,
        float share, bool followsPosture)
    {
        Quaternion pose = rest * (tailVisual ? tailVisual.WaveOffset(bone) : Quaternion.identity);
        if (followsPosture && bone.parent)
        {
            // The FBX bone axes differ from the animal's axes.
            Quaternion frame = Quaternion.Inverse(bone.parent.rotation * pose) * motor.transform.rotation;
            y = frame * Vector3.up;
            p = frame * Vector3.right;
        }
        Quaternion navigationPose = pose *
            Quaternion.AngleAxis(yaw * share, y.normalized) *
            Quaternion.AngleAxis(pitch * share, p.normalized);
        MBreathVisual breath = motor.BreathVisual;
        float breathWeight = breath ? breath.HeadPoseWeight : 0f;
        if (breathWeight <= 0f || !bone.parent) return navigationPose;

        Vector3 bodyRight = Quaternion.Inverse(bone.parent.rotation * pose) * motor.transform.right;
        Quaternion breathingPose = pose * Quaternion.AngleAxis(breath.HeadPitch * share, bodyRight);
        return Quaternion.Slerp(navigationPose, breathingPose, breathWeight);
    }

    /// <summary>Restores the original poses and resets the smoothing filters.</summary>
    void OnDisable()
    {
        if (!initialized)
        {
            return;
        }
        if (neck)
        {
            neck.localRotation = neckRest;
        }
        if (head)
        {
            head.localRotation = headRest;
        }
        yaw = pitch = yawVelocity = pitchVelocity = 0f;
    }
}
