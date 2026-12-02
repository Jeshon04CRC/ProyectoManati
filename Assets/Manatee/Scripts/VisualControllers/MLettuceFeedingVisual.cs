using UnityEngine;

/// <summary>
/// Lettuce feeding pose: both flippers grip the lettuce, the snout reaches for it and moves closer for each
/// bite, with food fragments emitted on every bite.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(55)]
public sealed class MLettuceFeedingVisual : MonoBehaviour
{
    /// <summary>Feeding sequence that provides the phase and progress.</summary>
    [SerializeField] MLettuceFeeding feeding;
    /// <summary>Neck bone and snout reference.</summary>
    [SerializeField] Transform neck, snout;
    /// <summary>Particles emitted per bite, and how many.</summary>
    [Header("Lettuce particles")]
    [SerializeField] ParticleSystem foodFragments;
    [SerializeField, Range(1, 32)] int fragmentsPerBite = 16;

    /// <summary>Half distance between the flipper grip points.</summary>
    [Header("Grip and snout")]
    [SerializeField, Min(0.02f)] float gripHalfWidth = 0.115f;
    /// <summary>Neck reach angle and forward travel towards the food.</summary>
    [SerializeField, Range(0f, 65f)] float headReachDegrees = 54f;
    [SerializeField, Range(0f, 0.35f)] float headTravel = 0.19f;

    /// <summary>Side, pitch and yaw motion of each bite.</summary>
    [Header("Bite motion")]
    [SerializeField, Range(0f, 0.04f)] float biteSideTravel = 0.018f;
    [SerializeField, Range(0f, 5f)] float bitePitch = 1.7f;
    [SerializeField, Range(0f, 5f)] float biteYaw = 1.2f;

    [Header("Feeding flipper limits (degrees)")]
    [Tooltip("Maximum left flipper base rotation from its normal pose.")]
    [SerializeField, Range(0f, 120f)] float leftShoulderDegrees = 92f;
    [Tooltip("Maximum left flipper tip curl from its normal pose.")]
    [SerializeField, Range(0f, 60f)] float leftTipDegrees = 18f;
    [Tooltip("Maximum right flipper base rotation from its normal pose.")]
    [SerializeField, Range(0f, 120f)] float rightShoulderDegrees = 92f;
    [Tooltip("Maximum right flipper tip curl from its normal pose.")]
    [SerializeField, Range(0f, 60f)] float rightTipDegrees = 18f;

    /// <summary>Inverse-kinematics helper for one flipper.</summary>
    sealed class Flipper
    {
        public readonly Transform Shoulder;
        readonly Transform wrist;
        readonly Vector3 endOffset;
        Quaternion baseShoulder, baseWrist;

        public Flipper(Transform shoulder, Transform wrist)
        {
            Shoulder = shoulder;
            this.wrist = wrist;
            Transform end = wrist.Find(wrist.name + "_end");
            endOffset = end ? wrist.InverseTransformPoint(end.position) :
                wrist.InverseTransformVector((wrist.position - shoulder.position) * 0.65f);
        }

        public Vector3 Hand => wrist.TransformPoint(endOffset);
        public void Capture()
        {
            baseShoulder = Shoulder.localRotation;
            baseWrist = wrist.localRotation;
        }

        public void Aim(Vector3 target, Vector3 elbowSide, float weight, float shoulderDegrees, float tipDegrees)
        {
            Vector3 origin = Shoulder.position;
            Vector3 delta = target - origin;
            Vector3 upper = wrist.position - origin;
            Vector3 lower = Hand - wrist.position;
            float a = upper.magnitude;
            float b = lower.magnitude;
            if (a < 0.001f || b < 0.001f || delta.sqrMagnitude < 0.00001f) return;

            // Aim the whole flipper first to retain its natural bend plane.
            Vector3 line = delta.normalized;
            Quaternion aim = Quaternion.FromToRotation(upper + lower, line);
            Vector3 pole = Vector3.ProjectOnPlane(aim * upper, line);
            if (pole.sqrMagnitude < 0.0025f * a * a) pole = Vector3.ProjectOnPlane(elbowSide, line);
            if (pole.sqrMagnitude < 0.00001f) pole = Vector3.ProjectOnPlane(Vector3.up, line);

            // The target is closer than the fingertip can reach within its bend limit.
            float maxBend = Mathf.Min(175f, Vector3.Angle(upper, lower) + tipDegrees) * Mathf.Deg2Rad;
            float minReach = Mathf.Sqrt(Mathf.Max(0f, a * a + b * b + 2f * a * b * Mathf.Cos(maxBend)));
            float length = Mathf.Clamp(delta.magnitude, minReach, a + b);
            float along = (a * a + length * length - b * b) / (2f * length);
            Vector3 elbow = line * along + pole.normalized * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Quaternion shoulderTurn = Quaternion.FromToRotation(upper, elbow);
            Quaternion tipTurn = Quaternion.FromToRotation(shoulderTurn * lower, line * length - elbow);
            Quaternion appliedShoulder = LimitedTurn(shoulderTurn, shoulderDegrees, weight);
            Shoulder.rotation = appliedShoulder * Shoulder.rotation;

            // Apply the bend in the flipper frame so the tip follows its base.
            Quaternion tipFrame = appliedShoulder * Quaternion.Inverse(shoulderTurn);
            wrist.rotation = tipFrame * LimitedTurn(tipTurn, tipDegrees, weight) * Quaternion.Inverse(tipFrame) *
                wrist.rotation;
        }

        static Quaternion LimitedTurn(Quaternion turn, float degrees, float weight) =>
            Quaternion.Slerp(Quaternion.identity, Quaternion.RotateTowards(Quaternion.identity, turn, degrees), weight);

        public void Restore()
        {
            Shoulder.localRotation = baseShoulder;
            wrist.localRotation = baseWrist;
        }
    }

    /// <summary>The two flippers.</summary>
    Flipper left, right;
    Transform frame;
    Quaternion baseNeck;
    Vector3 baseNeckPosition, localGrip;
    float leftSign, bitePhase;
    bool poseApplied;

    /// <summary>World grip point between the flippers.</summary>
    internal Vector3 GrabHeightPoint => frame.TransformPoint(localGrip);
    /// <summary>Horizontal distance from the body to the grip point.</summary>
    internal float GrabDistance => Vector3.ProjectOnPlane(GrabHeightPoint - frame.position, frame.up).magnitude;
    /// <summary>Offset from the grip centre to the left flipper.</summary>
    Vector3 LeftOffset => frame.TransformVector(Vector3.right * (leftSign * gripHalfWidth));

    /// <summary>Builds the flipper helpers and caches the rest pose.</summary>
    void Awake()
    {
        var fins = GetComponent<MFlipperVisual>();
        if (!feeding || !neck || !snout || !snout.IsChildOf(neck) || !fins ||
            !fins.leftCenter || !fins.leftTip || !fins.rightCenter || !fins.rightTip)
        {
            Debug.LogError("MLettuceFeedingVisual needs the snout and both flippers of the rig.", this);
            enabled = false;
            return;
        }

        frame = feeding.transform;
        left = new Flipper(fins.leftCenter, fins.leftTip);
        right = new Flipper(fins.rightCenter, fins.rightTip);
        leftSign = Mathf.Sign(Vector3.Dot(left.Shoulder.position - right.Shoulder.position, frame.right));
        Vector3 chest = (left.Shoulder.position + right.Shoulder.position) * 0.5f;
        // Position the lettuce below the chest within reach of the relaxed flippers.
        Vector3 grip = chest + frame.TransformVector(new Vector3(0f, -0.56f, 0.28f));
        localGrip = frame.InverseTransformPoint(grip);
    }

    /// <summary>Resets the bite phase.</summary>
    void OnEnable()
    {
        bitePhase = 0.65f;
        StartFragments();
    }

    /// <summary>Switches the particle system (e.g. per lagoon).</summary>
    internal void UseFragments(ParticleSystem fragments)
    {
        if (fragments == foodFragments) return;
        if (foodFragments) foodFragments.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        foodFragments = fragments;
        if (isActiveAndEnabled) StartFragments();
    }

    /// <summary>Emits fragments for a bite.</summary>
    void StartFragments()
    {
        if (!foodFragments) return;
        var main = foodFragments.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        foodFragments.Play();
    }

    /// <summary>True when both flippers can reach the food.</summary>
    internal bool CanGrab(Vector3 food, float tolerance = 1f)
    {
        Vector3 error = frame.InverseTransformPoint(food) - localGrip;
        return Mathf.Abs(error.x) <= 0.18f * tolerance && Mathf.Abs(error.y) <= 0.2f * tolerance &&
            Mathf.Abs(error.z) <= 0.14f * tolerance;
    }

    /// <summary>Restores the pose before the other visuals run.</summary>
    void Update() => Restore();

    /// <summary>Applies grip, reach and bite poses for the current phase.</summary>
    void LateUpdate()
    {
        var phase = feeding.Current;
        if (phase is MLettuceFeeding.Phase.Idle or MLettuceFeeding.Phase.Approaching)
        {
            bitePhase = 0.65f;
            return;
        }

        left.Capture();
        right.Capture();
        baseNeck = neck.localRotation;
        baseNeckPosition = neck.localPosition;
        poseApplied = true;
        float phaseProgress = feeding.Progress;
        float progress = MBodyRollPose.Ease(phaseProgress);
        bool reaching = phase == MLettuceFeeding.Phase.Reaching;
        bool carrying = phase == MLettuceFeeding.Phase.Carrying;
        bool eating = phase == MLettuceFeeding.Phase.Eating;
        float weight = reaching ? progress : phase == MLettuceFeeding.Phase.Recovering ? 1f - progress : 1f;
        Vector3 chest = (left.Shoulder.position + right.Shoulder.position) * 0.5f;
        Vector3 hold = chest + frame.TransformVector(new Vector3(0f, -0.08f, 0.25f));
        Vector3 grip = reaching ? feeding.FoodOrigin : carrying ? Vector3.Lerp(feeding.FoodOrigin, hold, progress) : hold;
        Vector3 side = frame.right * leftSign;
        left.Aim(grip + LeftOffset, side - frame.up * 0.55f, weight, leftShoulderDegrees, leftTipDegrees);
        right.Aim(grip - LeftOffset, -side - frame.up * 0.55f, weight, rightShoulderDegrees, rightTipDegrees);

        Vector3 food = (left.Hand + right.Hand) * 0.5f;
        if (carrying || eating)
        {
            Transform item = feeding.Lettuce;
            Quaternion holdRotation = frame.rotation * Quaternion.Euler(22f, 0f, 0f);
            item.SetPositionAndRotation(carrying ? Vector3.Lerp(feeding.FoodOrigin, food, progress) : food,
                carrying ? Quaternion.Slerp(feeding.FoodRotation, holdRotation, progress) : holdRotation);
            if (eating) item.localScale = feeding.FoodScale * Mathf.Lerp(1f, 0.1f, progress);
        }

        float mouthWeight = reaching ? 0f : carrying ? progress : weight;
        if (mouthWeight > 0f) ReachWithMouth(food, mouthWeight);
        if (eating) Bite(phaseProgress);
    }

    /// <summary>Moves the snout towards the food.</summary>
    void ReachWithMouth(Vector3 food, float weight)
    {
        Quaternion wanted = Quaternion.FromToRotation(snout.position - neck.position, food - neck.position) * neck.rotation;
        Quaternion reach = Quaternion.RotateTowards(neck.rotation, wanted, headReachDegrees);
        neck.rotation = Quaternion.Slerp(neck.rotation, reach, weight);
        neck.position += Vector3.ClampMagnitude(food - snout.position,
            frame.TransformVector(Vector3.forward * headTravel).magnitude) * weight;
    }

    /// <summary>Bite motion and fragments.</summary>
    void Bite(float progress)
    {
        float cycle = bitePhase + 2.25f * Time.deltaTime;
        bool completedBite = Mathf.FloorToInt(cycle) > Mathf.FloorToInt(bitePhase);
        bitePhase = Mathf.Repeat(cycle, 2f);
        float blend = Mathf.SmoothStep(0f, 1f, progress / 0.10f) *
            Mathf.SmoothStep(0f, 1f, (1f - progress) / 0.12f);
        // The side-to-side motion spans two bites, with a brief tilt per bite.
        float sway = Mathf.Sin(Mathf.PI * bitePhase) * blend;
        float dip = Mathf.Cos(2f * Mathf.PI * bitePhase) * blend;
        neck.position += frame.TransformVector(Vector3.right * (sway * biteSideTravel));
        neck.rotation = Quaternion.AngleAxis(sway * biteYaw, frame.up) *
            Quaternion.AngleAxis(dip * bitePitch, frame.right) * neck.rotation;
        if (!foodFragments || !completedBite) return;

        // Emit fragments outside the mesh and let them float in the water.
        Vector3 origin = snout.position + frame.TransformVector(new Vector3(0f, -0.035f, 0.13f));
        Quaternion direction = Quaternion.LookRotation(frame.forward + frame.up * 0.18f, frame.up);
        foodFragments.transform.SetPositionAndRotation(origin, direction);
        foodFragments.Emit(fragmentsPerBite);
    }

    /// <summary>Restores the neck and flippers.</summary>
    void Restore()
    {
        if (!poseApplied) return;
        left.Restore();
        right.Restore();
        neck.localRotation = baseNeck;
        neck.localPosition = baseNeckPosition;
        poseApplied = false;
    }

    /// <summary>Restores the pose when disabled.</summary>
    void OnDisable()
    {
        Restore();
        if (foodFragments) foodFragments.Stop();
    }
}
