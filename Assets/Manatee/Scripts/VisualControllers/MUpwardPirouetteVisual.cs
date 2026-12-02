using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Upward pirouette: a full roll that travels from the head to the tail with a small delay per joint, used
/// while ascending. Returns smoothly to the swim pose afterwards.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(50)]
public sealed class MUpwardPirouetteVisual : MonoBehaviour
{
    /// <summary>Visual root of the rig.</summary>
    [SerializeField] Transform visualPivot;
    /// <summary>Duration of the turn, delay per joint and blend time back to swimming.</summary>
    [SerializeField, Min(0.5f)] float turnSeconds = 2.1f;
    [SerializeField, Range(0.01f, 0.08f)] float jointDelay = 0.045f;
    [SerializeField, Min(0.15f)] float swimReturnSeconds = 0.7f;

    /// <summary>A bone, its rest rotation and its stage along the body.</summary>
    sealed class Joint
    {
        public Transform Bone;
        public Quaternion RestInFrame;
        public Quaternion BaseLocalRotation;
        public Quaternion BaseWorldRotation;
        public float Delay;
    }

    /// <summary>Bones that take part in the turn.</summary>
    readonly List<Joint> joints = new List<Joint>();
    Transform frame;
    double startedAt = double.NegativeInfinity;
    float lastDelay;
    bool poseApplied;

    /// <summary>Seconds since the pirouette started.</summary>
    float Elapsed => (float)(Time.timeAsDouble - startedAt);
    /// <summary>Turn duration including the delay of the last joint.</summary>
    float SpinDuration => turnSeconds + lastDelay;
    /// <summary>True until the pirouette and the return blend finish.</summary>
    public bool IsPlaying => Elapsed < SpinDuration + swimReturnSeconds;
    /// <summary>0..1 blend back into swimming.</summary>
    internal float SwimReturnBlend => Mathf.SmoothStep(0f, 1f, (Elapsed - SpinDuration) / swimReturnSeconds);
    /// <summary>Lift weight requested from the motor during the turn.</summary>
    internal float AscentWeight => Elapsed < SpinDuration
        ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(Elapsed / SpinDuration)) : 0f;

    /// <summary>Collects the rig joints and their stages.</summary>
    void Awake()
    {
        var gaze = GetComponent<MGazeVisual>();
        var tail = GetComponent<MTailVisual>();
        var flippers = GetComponent<MFlipperVisual>();
        if (!visualPivot || !visualPivot.parent || !gaze || !gaze.neck ||
            !tail || tail.bones == null || !flippers)
        {
            Debug.LogError("MUpwardPirouetteVisual needs VisualPivot and the gaze, tail and flipper rig.", this);
            enabled = false;
            return;
        }

        frame = visualPivot.parent;
        int lastStage = 0;
        var stages = new Dictionary<Transform, int>();
        AddJoint(stages, gaze.head ? gaze.head : gaze.neck, 0);
        AddJoint(stages, gaze.neck, gaze.head ? 1 : 0);
        AddJoint(stages, visualPivot, 2);
        for (int i = 0, stage = 2; i < tail.bones.Length; i++)
            if (AddJoint(stages, tail.bones[i], stage)) stage++;
        AddJoint(stages, flippers.leftCenter, 3);
        AddJoint(stages, flippers.rightCenter, 3);
        AddJoint(stages, flippers.leftTip, 4);
        AddJoint(stages, flippers.rightTip, 4);

        // Apply parent rotations first even though the head leads the visual turn.
        Quaternion inverseFrame = Quaternion.Inverse(frame.rotation);
        foreach (Transform bone in visualPivot.GetComponentsInChildren<Transform>(true))
        {
            if (!stages.TryGetValue(bone, out int stage)) continue;
            joints.Add(new Joint
            {
                Bone = bone,
                RestInFrame = inverseFrame * bone.rotation,
                Delay = stage * jointDelay
            });
            lastStage = Mathf.Max(lastStage, stage);
        }
        lastDelay = lastStage * jointDelay;
    }

    /// <summary>Adds a bone at the given stage if it is not already registered.</summary>
    static bool AddJoint(Dictionary<Transform, int> stages, Transform bone, int stage) =>
        bone && stages.TryAdd(bone, stage);

    /// <summary>Starts a pirouette.</summary>
    public void Play()
    {
        if (isActiveAndEnabled && !IsPlaying)
            startedAt = Time.timeAsDouble;
    }

    /// <summary>Stops the pirouette and restores the pose.</summary>
    internal void Cancel()
    {
        startedAt = double.NegativeInfinity;
        RestoreBasePose();
    }

    /// <summary>Restores the base pose before the other visuals run.</summary>
    void Update() => RestoreBasePose();

    /// <summary>Applies the staged roll.</summary>
    void LateUpdate()
    {
        if (!IsPlaying) return;
        float elapsed = Elapsed;

        foreach (var joint in joints)
        {
            joint.BaseLocalRotation = joint.Bone.localRotation;
            joint.BaseWorldRotation = joint.Bone.rotation;
        }

        Quaternion reference = frame.rotation;
        float entry = Mathf.SmoothStep(0f, 1f, elapsed / 0.20f);
        foreach (var joint in joints)
        {
            // Interpolate the scalar angle to preserve the direction through 180 degrees.
            float jointTime = elapsed - joint.Delay;
            float progress = Mathf.Clamp01(jointTime / turnSeconds);
            float pitch = Mathf.SmoothStep(0f, -360f, progress);
            Quaternion heading = Quaternion.AngleAxis(pitch, Vector3.right);
            float recovery = Mathf.SmoothStep(0f, 1f, (jointTime - turnSeconds) / swimReturnSeconds);
            joint.Bone.rotation = Quaternion.Slerp(joint.BaseWorldRotation,
                reference * heading * joint.RestInFrame, entry * (1f - recovery));
        }
        poseApplied = true;
    }

    /// <summary>Restores every joint to the pose saved this frame.</summary>
    void RestoreBasePose()
    {
        if (!poseApplied) return;
        foreach (var joint in joints)
            joint.Bone.localRotation = joint.BaseLocalRotation;
        poseApplied = false;
    }

    void OnDisable() => Cancel();
}
