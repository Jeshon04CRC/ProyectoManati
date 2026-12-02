using System;
using UnityEngine;

/// <summary>
/// Prone rest on the bottom with two blendable poses (belly down, or neck down) layered over the swim
/// animation, with subtle idle motion.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(51)]
public sealed class MProneRestVisual : MonoBehaviour
{
    /// <summary>Requested pose (Swimming exits the rest).</summary>
    public enum Mode
    {
        [InspectorName("Swimming")] Swimming,
        [InspectorName("Belly down")] BellyDown,
        [InspectorName("Neck down")] NeckDown
    }

    /// <summary>Angles that define a prone pose.</summary>
    [Serializable]
    struct RestPose
    {
        [Tooltip("Torso pitch. Negative values lift the chest.")]
        [Range(-25f, 25f)] public float torsoPitch;
        [Tooltip("Neck pitch. Positive values lower the snout.")]
        [Range(-20f, 55f)] public float neckPitch;
        [Tooltip("Tail drop distributed across the rear bones.")]
        [Range(0f, 22f)] public float tailDrop;
        [Tooltip("Angles in degrees. X moves toward the belly, Y sweeps toward the tail, and Z curls the tip.")]
        public Vector3 leftFlipper;
        [Tooltip("Angles in degrees. X moves toward the belly, Y sweeps toward the tail, and Z curls the tip.")]
        public Vector3 rightFlipper;
    }

    /// <summary>Visual root of the rig.</summary>
    [SerializeField] Transform visualPivot;
    /// <summary>Belly-down pose.</summary>
    [Header("Rest poses")]
    [SerializeField] RestPose bellyDown = new RestPose
    {
        neckPitch = -4f,
        tailDrop = 8f,
        leftFlipper = new Vector3(38f, 38f, 7f),
        rightFlipper = new Vector3(38f, 38f, 7f)
    };
    /// <summary>Neck-down pose.</summary>
    [SerializeField] RestPose neckDown = new RestPose
    {
        torsoPitch = -14f,
        neckPitch = 38f,
        tailDrop = 14f,
        leftFlipper = new Vector3(48f, 18f, 4f),
        rightFlipper = new Vector3(48f, 18f, 4f)
    };
    /// <summary>Transition durations and delay between segments.</summary>
    [Header("Transition")]
    [SerializeField, Min(0.15f)] float enterSeconds = 1.65f;
    [SerializeField, Min(0.15f)] float returnSeconds = 1.4f;
    [SerializeField, Range(0f, 0.12f)] float jointDelay = 0.065f;
    /// <summary>Idle motion period and amplitudes.</summary>
    [Header("Subtle motion")]
    [SerializeField, Min(1f)] float idlePeriod = 4.8f;
    [SerializeField, Range(0f, 4f)] float bodySway = 1.25f;
    [SerializeField, Range(0f, 3f)] float spineMotion = 0.8f;
    [SerializeField, Range(0f, 1.5f)] float flipperMotion = 0.3f;

    MBodyRollPose pose;
    MFlipperVisual fins;
    Transform neck;
    Transform[] spine;
    Func<int, float> sampleAmount;
    Vector2[] transitionFrom;
    Vector2 target;
    Mode requested;
    int neckStage, tailStart;
    float duration, idlePhase;
    double startedAt;
    bool transitioning;

    /// <summary>True while resting or transitioning.</summary>
    public bool IsPlaying => isActiveAndEnabled && (requested != Mode.Swimming || transitioning);
    /// <summary>Weight of the swimming animation still visible.</summary>
    internal float SwimWeight => 1f - AmountAt(pose.TorsoStage);
    /// <summary>Head look angles applied while resting.</summary>
    internal Vector2 RestLook { get; set; }

    /// <summary>Binds the pose helper to the rig.</summary>
    void Awake()
    {
        pose = MBodyRollPose.Bind(visualPivot, this);
        if (pose == null)
        {
            enabled = false;
            return;
        }
        fins = GetComponent<MFlipperVisual>();
        neck = GetComponent<MGazeVisual>().neck;
        spine = GetComponent<MTailVisual>().bones;
        tailStart = Mathf.Max(0, spine.Length - 5);
        neckStage = Mathf.Min(pose.LastStage, pose.TorsoStage + 2);
        transitionFrom = new Vector2[pose.LastStage + 1];
        sampleAmount = AmountAt;
    }

    /// <summary>Starts a transition to <paramref name="mode"/>.</summary>
    internal void SetMode(Mode mode)
    {
        if (!isActiveAndEnabled || requested == mode) return;

        for (int stage = 0; stage < transitionFrom.Length; stage++)
            transitionFrom[stage] = WeightsAt(stage);
        requested = mode;
        target = mode switch
        {
            Mode.BellyDown => Vector2.right,
            Mode.NeckDown => Vector2.up,
            _ => Vector2.zero
        };
        startedAt = Time.timeAsDouble;
        duration = mode == Mode.Swimming ? returnSeconds : enterSeconds;
        transitioning = true;
    }

    /// <summary>Seconds since the transition started.</summary>
    float Elapsed => (float)(Time.timeAsDouble - startedAt);

    /// <summary>Blend weights (belly-down, neck-down) of a segment stage.</summary>
    Vector2 WeightsAt(int stage) => transitioning
        ? Vector2.LerpUnclamped(transitionFrom[stage], target, MBodyRollPose.Ease((Elapsed - stage * jointDelay) / duration))
        : target;

    /// <summary>Total rest amount of a segment stage.</summary>
    float AmountAt(int stage)
    {
        Vector2 weights = WeightsAt(stage);
        return weights.x + weights.y;
    }

    /// <summary>Restores the swim pose before the other visuals run.</summary>
    void Update() => pose?.Restore();

    /// <summary>Applies the blended pose and idle motion.</summary>
    void LateUpdate()
    {
        if (!IsPlaying) return;
        transitioning = transitioning && Elapsed < duration + pose.LastStage * jointDelay;
        if (!IsPlaying)
        {
            idlePhase = 0f;
            return;
        }

        // Restore the neutral pose segment by segment with the belly down.
        pose.Apply(0f, sampleAmount);
        idlePhase = Mathf.Repeat(idlePhase + Time.deltaTime / idlePeriod, 1f);
        float phase = idlePhase * 2f * Mathf.PI;
        Vector2 torso = WeightsAt(pose.TorsoStage);
        float sway = bodySway * (torso.x + torso.y);
        float pitch = Mix(torso, bellyDown.torsoPitch, neckDown.torsoPitch);
        visualPivot.rotation *= Quaternion.Euler(pitch + 0.45f * sway * Mathf.Cos(phase), 0f, sway * Mathf.Sin(phase));

        PoseSpine(phase);
        Vector3 right = visualPivot.right;
        Vector2 head = WeightsAt(neckStage);
        float nod = spineMotion * (head.x + head.y) * 0.45f * Mathf.Sin(phase + 0.45f);
        neck.rotation = Quaternion.AngleAxis(Mix(head, bellyDown.neckPitch, neckDown.neckPitch) + nod, right) * neck.rotation;
        pose.ApplyRestLook(RestLook, head.x + head.y);
        PoseFlipper(fins.leftCenter, fins.leftTip, -right, bellyDown.leftFlipper, neckDown.leftFlipper, phase);
        PoseFlipper(fins.rightCenter, fins.rightTip, right, bellyDown.rightFlipper, neckDown.rightFlipper, phase - 0.35f);
    }

    /// <summary>Bends the spine towards the pose.</summary>
    void PoseSpine(float phase)
    {
        float previousPitch = 0f;
        for (int i = 0; i < spine.Length; i++)
        {
            Transform bone = spine[i];
            if (!bone || bone == neck) continue;

            Vector2 weights = WeightsAt(Mathf.Min(MBodyRollPose.Torso + i, pose.LastStage));
            float drop = Mix(weights, bellyDown.tailDrop, neckDown.tailDrop);
            float tailFraction = MBodyRollPose.Ease((i - tailStart + 1f) / (spine.Length - tailStart));
            float pitch = -drop * tailFraction;
            float pulse = phase - 0.52f * i;
            float idle = spineMotion * (weights.x + weights.y) * (i == 0 ? 0.75f : 0.28f);
            bone.rotation = Quaternion.AngleAxis(idle * 0.35f * Mathf.Cos(pulse), visualPivot.up) *
                Quaternion.AngleAxis(pitch - previousPitch + idle * Mathf.Sin(pulse), visualPivot.right) * bone.rotation;
            previousPitch = pitch;
        }
    }

    /// <summary>Places one flipper for the pose.</summary>
    void PoseFlipper(Transform center, Transform tip, Vector3 outward, Vector3 normal, Vector3 lowered, float phase)
    {
        Vector2 shoulder = WeightsAt(MBodyRollPose.FlipperCenter);
        float tuck = shoulder.x + shoulder.y;
        float curl = AmountAt(MBodyRollPose.FlipperTip);
        float neckFraction = tuck > 0f ? shoulder.y / tuck : 0f;
        Vector3 angles = Vector3.Lerp(normal, lowered, neckFraction);
        angles.x += flipperMotion * Mathf.Sin(phase);
        MBodyRollPose.FoldFlipper(visualPivot, center, tip, outward, angles, tuck, curl);
    }

    /// <summary>Weighted mix of the two pose values.</summary>
    static float Mix(Vector2 weights, float normal, float lowered) => weights.x * normal + weights.y * lowered;

    /// <summary>Leaves the pose immediately.</summary>
    internal void Cancel()
    {
        requested = Mode.Swimming;
        target = Vector2.zero;
        transitioning = false;
        idlePhase = 0f;
        pose?.Restore();
    }

    void OnDisable() => Cancel();
}
