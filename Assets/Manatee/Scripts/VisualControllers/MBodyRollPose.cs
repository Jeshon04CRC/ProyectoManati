using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shared helper for the rest visuals: rolls the rig segment by segment (stages from the head to the tail) on
/// top of the current frame's swimming pose, and restores that pose afterwards.
/// </summary>
internal sealed class MBodyRollPose
{
    /// <summary>Stage indices of the torso, flipper bases and flipper tips.</summary>
    internal const int Torso = 2;
    internal const int FlipperCenter = 3;
    internal const int FlipperTip = 4;

    /// <summary>A bone, its pose this frame and its stage.</summary>
    sealed class Joint
    {
        public Transform Bone;
        public int Stage;
        public Quaternion Neutral;
        public Quaternion Animated;
        public Quaternion LocalBeforeRoll;
    }

    readonly Transform frame, pivot, neck;
    readonly List<Joint> joints = new List<Joint>();
    bool applied;

    /// <summary>Highest stage (the tail tip).</summary>
    internal int LastStage { get; }
    /// <summary>Stage of the torso.</summary>
    internal int TorsoStage => Torso;

    /// <summary>Collects the gaze, tail and flipper bones of the rig under <paramref name="pivot"/>.</summary>
    internal static MBodyRollPose Bind(Transform pivot, Component controller)
    {
        var gaze = controller.GetComponent<MGazeVisual>();
        var tail = controller.GetComponent<MTailVisual>();
        var fins = controller.GetComponent<MFlipperVisual>();
        if (!pivot || !pivot.parent || !gaze || !gaze.neck || !tail || tail.bones == null ||
            !fins || !fins.leftCenter || !fins.rightCenter || !fins.leftTip || !fins.rightTip)
        {
            Debug.LogError("Body roll needs VisualPivot and the gaze, tail and flipper bones.", controller);
            return null;
        }

        return new MBodyRollPose(pivot, gaze, tail, fins);
    }

    MBodyRollPose(Transform pivot, MGazeVisual gaze, MTailVisual tail, MFlipperVisual fins)
    {
        this.pivot = pivot;
        neck = gaze.neck;
        frame = pivot.parent;
        var stages = new Dictionary<Transform, int>();
        if (gaze.head) stages.TryAdd(gaze.head, 0);
        stages.TryAdd(gaze.neck, gaze.head ? 1 : 0);
        var spine = new List<Transform>();
        foreach (var bone in tail.bones)
            if (bone && !stages.ContainsKey(bone) && !spine.Contains(bone)) spine.Add(bone);

        stages.Add(pivot, TorsoStage);
        for (int i = 0; i < spine.Count; i++)
            stages.TryAdd(spine[i], Torso + i);

        stages.TryAdd(fins.leftCenter, FlipperCenter);
        stages.TryAdd(fins.rightCenter, FlipperCenter);
        stages.TryAdd(fins.leftTip, FlipperTip);
        stages.TryAdd(fins.rightTip, FlipperTip);

        Quaternion inverse = Quaternion.Inverse(frame.rotation);
        foreach (Transform bone in pivot.GetComponentsInChildren<Transform>(true))
        {
            if (!stages.TryGetValue(bone, out int stage)) continue;
            joints.Add(new Joint { Bone = bone, Stage = stage, Neutral = inverse * bone.rotation });
            LastStage = Mathf.Max(LastStage, stage);
        }
    }

    /// <summary>Smooth ease-in-out curve.</summary>
    internal static float Ease(float time)
    {
        float t = Mathf.Clamp01(time);
        return t * t * t * (10f + t * (-15f + 6f * t));
    }

    /// <summary>Folds a flipper (base and tip) towards the body.</summary>
    internal static void FoldFlipper(Transform pivot, Transform center, Transform tip, Vector3 outward,
        Vector3 angles, float tuck, float curl)
    {
        Vector3 span = tip.position - center.position;
        if (span.sqrMagnitude <= 0.00001f) return;
        Vector3 belly = -pivot.up;
        float sweep = angles.y * Mathf.Deg2Rad;
        float fold = angles.x * Mathf.Deg2Rad;
        Vector3 alongBody = outward * Mathf.Cos(sweep) - pivot.forward * Mathf.Sin(sweep);
        Vector3 direction = alongBody * Mathf.Cos(fold) + belly * Mathf.Sin(fold);
        Quaternion correction = Quaternion.FromToRotation(span, direction);
        center.rotation = Quaternion.Slerp(Quaternion.identity, correction, tuck) * center.rotation;

        Vector3 bendAxis = Vector3.Cross(direction, belly).normalized;
        tip.rotation = Quaternion.AngleAxis(angles.z * curl, bendAxis) * tip.rotation;
    }

    /// <summary>Rolls each stage by <paramref name="degrees"/> × progress(stage).</summary>
    internal void Apply(float degrees, Func<int, float> progress)
    {
        Quaternion reference = frame.rotation;
        Quaternion inverse = Quaternion.Inverse(reference);
        foreach (var joint in joints)
        {
            joint.LocalBeforeRoll = joint.Bone.localRotation;
            joint.Animated = inverse * joint.Bone.rotation;
        }

        // Apply every bone angle in the same frame so bend does not accumulate along the chain.
        foreach (var joint in joints)
        {
            float roll = progress(joint.Stage);
            Quaternion pose = Quaternion.Slerp(joint.Animated, joint.Neutral, roll);
            joint.Bone.rotation = reference * Quaternion.AngleAxis(degrees * roll, Vector3.forward) * pose;
        }
        applied = true;
    }

    /// <summary>Adds a head look on top of the roll.</summary>
    internal void ApplyRestLook(Vector2 angles, float weight)
    {
        if (angles.sqrMagnitude < 0.0001f || weight <= 0f) return;
        neck.rotation = Quaternion.AngleAxis(angles.x * weight, pivot.up) *
            Quaternion.AngleAxis(-angles.y * weight, pivot.right) * neck.rotation;
    }

    /// <summary>Restores the swimming pose captured this frame.</summary>
    internal void Restore()
    {
        if (!applied) return;
        foreach (var joint in joints)
            joint.Bone.localRotation = joint.LocalBeforeRoll;
        applied = false;
    }
}
