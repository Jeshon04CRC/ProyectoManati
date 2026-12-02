using System;
using UnityEngine;

/// <summary>
/// Belly-up rest: rolls the body onto its back segment by segment (head first, tail last), folds the
/// flippers on the belly, lifts the snout, drops the tail tip and adds a slow sway. Reverses on exit.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(50)]
public sealed class MBellyUpRestVisual : MonoBehaviour
{
    /// <summary>Visual root rotated by the roll.</summary>
    [SerializeField] Transform visualPivot;
    /// <summary>Duration of the roll into and out of the pose, and delay between consecutive segments.</summary>
    [Header("Transition")]
    [SerializeField, Min(0.1f)] float rollSeconds = 2.05f;
    [SerializeField, Min(0.1f)] float returnSeconds = 1.85f;
    [SerializeField, Range(0.01f, 0.08f)] float jointDelay = 0.06f;

    /// <summary>Folded flipper pose (degrees).</summary>
    [Serializable]
    struct FlipperPose
    {
        [Tooltip("Inward flipper angle toward the belly, in degrees.")]
        [Range(0f, 180f)] public float foldTowardBelly;
        [Tooltip("Flipper sweep toward the tail in degrees. Negative values sweep forward.")]
        [Range(-45f, 180f)] public float sweepBack;
        [Tooltip("Flipper tip curl toward the belly.")]
        [Range(-25f, 180f)] public float tipCurl;

        public Vector3 Angles => new Vector3(foldTowardBelly, sweepBack, tipCurl);
    }

    /// <summary>Folded pose of each flipper.</summary>
    [Header("Rest pose")]
    [SerializeField] FlipperPose leftFlipper = new FlipperPose { foldTowardBelly = 58f, sweepBack = 24f, tipCurl = 8f };
    [SerializeField] FlipperPose rightFlipper = new FlipperPose { foldTowardBelly = 58f, sweepBack = 24f, tipCurl = 8f };
    [SerializeField, Range(0f, 20f), Tooltip("Degrees the snout lifts after finishing the roll.")]
    float headLift = 7f;
    [SerializeField, Range(0f, 0.65f), Tooltip("Delay of the snout behind the torso roll, in seconds.")]
    float headLiftDelay = 0.22f;
    [SerializeField, Range(0.08f, 0.65f), Tooltip("Smoothing of the snout when rising and lowering, in seconds.")]
    float headSmoothTime = 0.28f;

    [Header("Resting tail and sway")]
    [SerializeField, Range(0f, 22f), Tooltip("Total tail-tip drop in degrees, distributed across the final bones.")]
    float tailDrop = 8f;
    [SerializeField, Range(0f, 5f), Tooltip("Amplitude of visual body sway. Zero disables sway.")]
    float swayDegrees = 1.6f;
    [SerializeField, Min(1f), Tooltip("Seconds per sway cycle.")]
    float swayPeriod = 5.5f;

    [Header("Bone motion during rest")]
    [SerializeField, Range(0f, 3f), Tooltip("Maximum bend of one body segment, in degrees.")]
    float bodyIdleDegrees = 1.1f;
    [SerializeField, Range(0f, 1.5f), Tooltip("Movement of the tucked flippers in degrees. Zero keeps the pose fixed.")]
    float flipperIdleDegrees = 0.25f;
    [SerializeField, Min(1f), Tooltip("Seconds per bone motion cycle.")]
    float idlePeriod = 4.8f;

    MBodyRollPose pose;
    MFlipperVisual fins;
    Transform head;
    Transform[] tailBones;
    int tailStart;
    Func<int, float> sampleRoll;
    float[] start;
    Vector3 leftAngles, rightAngles;
    float headAngle, headVelocity, tailAngle, swayAngle, swayPhase, transitionSeconds;
    float bodyIdleAngle, flipperIdleAngle, idlePhase;
    double startedAt;
    bool requested, transitioning;

    /// <summary>True while resting or transitioning.</summary>
    public bool IsPlaying => isActiveAndEnabled && (requested || transitioning);
    /// <summary>Weight of the swimming animation still visible (1 = swimming, 0 = fully rolled).</summary>
    internal float SwimWeight => 1f - RollAt(pose.TorsoStage);
    /// <summary>Head look angles applied while resting.</summary>
    internal Vector2 RestLook { get; set; }
    /// <summary>Seconds since the transition started.</summary>
    float Elapsed => (float)(Time.timeAsDouble - startedAt);

    /// <summary>Binds the roll pose to the rig.</summary>
    void Awake()
    {
        pose = MBodyRollPose.Bind(visualPivot, this);
        if (pose == null)
        {
            enabled = false;
            return;
        }
        fins = GetComponent<MFlipperVisual>();
        var gaze = GetComponent<MGazeVisual>();
        head = gaze.head ? gaze.head : gaze.neck;
        tailBones = GetComponent<MTailVisual>().bones;
        // The first segment of the wave includes the chest and neck.
        tailStart = Mathf.Max(2, tailBones.Length - 5);
        start = new float[pose.LastStage + 1];
        sampleRoll = PoseRollAt;
        leftAngles = leftFlipper.Angles;
        rightAngles = rightFlipper.Angles;
        tailAngle = tailDrop;
        swayAngle = swayDegrees;
        bodyIdleAngle = bodyIdleDegrees;
        flipperIdleAngle = flipperIdleDegrees;
    }

    /// <summary>Starts rolling into (true) or out of (false) the rest pose.</summary>
    public void SetResting(bool resting)
    {
        if (!isActiveAndEnabled || requested == resting) return;
        // Cache each segment's bend so the pose can reverse an unfinished roll.
        for (int stage = 0; stage < start.Length; stage++)
            start[stage] = RollAt(stage);
        requested = resting;
        transitioning = true;
        transitionSeconds = resting ? rollSeconds : returnSeconds;
        startedAt = Time.timeAsDouble;
    }

    /// <summary>Roll progress (0..1) of a segment stage now.</summary>
    float RollAt(int stage) => transitioning ? RollAt(stage, Elapsed) : requested ? 1f : 0f;

    float RollAt(int stage, float elapsed)
    {
        float t = (elapsed - stage * jointDelay) / transitionSeconds;
        return Mathf.Lerp(start[stage], requested ? 1f : 0f, MBodyRollPose.Ease(t));
    }

    /// <summary>Eased roll of a segment used by the pose.</summary>
    float PoseRollAt(int stage)
    {
        // The snout leads the roll and follows the torso through the remainder.
        float roll = RollAt(stage);
        return stage == 0 ? Mathf.Lerp(roll, RollAt(pose.TorsoStage), 0.35f) : roll;
    }

    /// <summary>Restores the swim pose before the other visuals run.</summary>
    void Update() => pose?.Restore();

    /// <summary>Applies the roll, folded flippers, snout lift, sway and idle motion.</summary>
    void LateUpdate()
    {
        if (!IsPlaying) return;
        if (transitioning)
        {
            transitioning = Elapsed < transitionSeconds + pose.LastStage * jointDelay;
            if (!IsPlaying)
            {
                headAngle = headVelocity = 0f;
                return;
            }
        }

        pose.Apply(180f, sampleRoll);
        // Blend Inspector adjustments into the pose during Play mode.
        float tune = 1f - Mathf.Exp(-12f * Time.deltaTime);
        leftAngles = Vector3.Lerp(leftAngles, leftFlipper.Angles, tune);
        rightAngles = Vector3.Lerp(rightAngles, rightFlipper.Angles, tune);
        tailAngle = Mathf.Lerp(tailAngle, tailDrop, tune);
        swayAngle = Mathf.Lerp(swayAngle, swayDegrees, tune);
        bodyIdleAngle = Mathf.Lerp(bodyIdleAngle, bodyIdleDegrees, tune);
        flipperIdleAngle = Mathf.Lerp(flipperIdleAngle, flipperIdleDegrees, tune);

        float settled = MBodyRollPose.Ease(Mathf.InverseLerp(0.65f, 1f, RollAt(pose.LastStage)));
        SwayAndDropTail(settled);

        idlePhase = Mathf.Repeat(idlePhase + Time.deltaTime / Mathf.Max(1f, idlePeriod), 1f);
        float phase = idlePhase * 2f * Mathf.PI;
        float bodyMotion = bodyIdleAngle * settled;
        float finMotion = flipperIdleAngle * settled;

        float shoulder = RollAt(MBodyRollPose.FlipperCenter);
        float tip = RollAt(MBodyRollPose.FlipperTip);
        FoldFlipper(fins.leftCenter, fins.leftTip, -visualPivot.right, IdleFinAngles(leftAngles, phase - 0.8f, finMotion), shoulder, tip);
        FoldFlipper(fins.rightCenter, fins.rightTip, visualPivot.right, IdleFinAngles(rightAngles, phase - 1.05f, finMotion), shoulder, tip);
        AnimateSpine(phase, bodyMotion);
        float nod = 0.60f * bodyMotion * Mathf.Sin(phase + 0.45f);
        ApplyHeadLift(nod);
        pose.ApplyRestLook(RestLook, PoseRollAt(0));
    }

    /// <summary>Lifts the snout after the roll.</summary>
    void ApplyHeadLift(float nod)
    {
        float support = requested
            ? RollAt(pose.TorsoStage, Elapsed - headLiftDelay)
            : PoseRollAt(0);
        float lift = MBodyRollPose.Ease(Mathf.InverseLerp(0.58f, 1f, support));
        headAngle = Mathf.SmoothDamp(headAngle, headLift * lift + nod, ref headVelocity, headSmoothTime);
        float weight = MBodyRollPose.Ease(Mathf.InverseLerp(0f, 0.30f, PoseRollAt(0)));
        head.rotation = Quaternion.AngleAxis(headAngle * weight, visualPivot.right) * head.rotation;
    }

    /// <summary>Subtle idle bend of the spine.</summary>
    void AnimateSpine(float phase, float amount)
    {
        if (amount <= 0f) return;
        for (int i = 0; i < tailBones.Length; i++)
        {
            Transform bone = tailBones[i];
            if (!bone || bone == head) continue;
            // Rear segments inherit chest bend and add a smaller wave.
            float segmentAngle = amount * (i == 0 ? 1f : 0.34f);
            float pulse = phase - 0.56f * i;
            Quaternion bend = Quaternion.AngleAxis(segmentAngle * Mathf.Sin(pulse), visualPivot.right);
            Quaternion sweep = Quaternion.AngleAxis(0.28f * segmentAngle * Mathf.Cos(pulse), visualPivot.up);
            bone.rotation = sweep * bend * bone.rotation;
        }
    }

    /// <summary>Subtle idle motion of the folded flippers.</summary>
    static Vector3 IdleFinAngles(Vector3 angles, float phase, float amount)
    {
        angles.x += amount * Mathf.Sin(phase);
        angles.z += 0.6f * amount * Mathf.Sin(phase - 0.35f);
        return angles;
    }

    /// <summary>Body sway and tail-tip drop.</summary>
    void SwayAndDropTail(float settled)
    {
        swayPhase = Mathf.Repeat(swayPhase + Time.deltaTime / Mathf.Max(1f, swayPeriod), 1f);
        float phase = swayPhase * 2f * Mathf.PI;
        float sway = swayAngle * settled;
        visualPivot.rotation *= Quaternion.Euler(0.45f * sway * Mathf.Cos(phase), 0f, sway * Mathf.Sin(phase));

        float previous = 0f;
        int length = tailBones.Length - tailStart;
        for (int i = tailStart; i < tailBones.Length; i++)
        {
            Transform bone = tailBones[i];
            if (!bone) continue;
            float pitch = tailAngle * settled * MBodyRollPose.Ease((i - tailStart + 1f) / length);
            // Each segment adds the angular difference from its parent.
            bone.rotation = Quaternion.AngleAxis(pitch - previous, visualPivot.right) * bone.rotation;
            previous = pitch;
        }
    }

    /// <summary>Folds one flipper towards the belly.</summary>
    void FoldFlipper(Transform center, Transform tip, Vector3 outward, Vector3 angles,
        float shoulder, float tipProgress)
    {
        float tuck = MBodyRollPose.Ease(Mathf.InverseLerp(0.24f, 1f, shoulder));
        float curl = MBodyRollPose.Ease(Mathf.InverseLerp(0.4f, 1f, tipProgress));
        MBodyRollPose.FoldFlipper(visualPivot, center, tip, outward, angles, tuck, curl);
    }

    /// <summary>Leaves the pose immediately.</summary>
    internal void Cancel()
    {
        requested = transitioning = false;
        headAngle = headVelocity = 0f;
        pose?.Restore();
    }

    void OnDisable() => Cancel();
}
