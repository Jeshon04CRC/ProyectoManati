using System;
using Unity.MLAgents;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// Learned head-gaze channel of the joint swimming policy.
/// </summary>
/// <remarks>
/// <para>Each decision it writes <see cref="LearnedObservationCount"/> values: up to
/// <see cref="CandidateCount"/> visible interest points (presence, squashed priority and normalized yaw/pitch),
/// followed by the current head angles and angular velocity.</para>
/// <para>The policy drives yaw and pitch through <see cref="Apply"/>. Commands are smoothed, speed limited and
/// clamped to the neck limits before the visual rig (<see cref="MGazeVisual"/>) bends the bones.</para>
/// <para>While a trainer is connected, an internal evaluator picks the highest-priority visible point as a
/// reference and adds a small shaping reward for keeping it fixated. That reference is never observed by the
/// policy and never moves the head directly.</para>
/// <para>Scripted behaviour (VR experiment, showcase) can override the policy with
/// <see cref="SetExternalFocus"/>.</para>
/// </remarks>
[DisallowMultipleComponent]
public sealed class MHeadGazeController : MonoBehaviour
{
    /// <summary>Maximum number of visible interest points written to the observation vector.</summary>
    public const int CandidateCount = 8;

    /// <summary>Observation size of this channel: four values per candidate plus head angles (2) and angular velocity (2).</summary>
    public const int LearnedObservationCount = CandidateCount * 4 + 4;

    /// <summary>Visual rig that turns the head angles into neck and head bone rotations.</summary>
    public MGazeVisual rig;

    /// <summary>Line-of-sight sensor that lists the visible <see cref="MVisualInterest"/> points.</summary>
    public MVisualAttentionSensor vision;

    /// <summary>Optional auditory controller. When present it scales down the visual shaping reward.</summary>
    [System.NonSerialized] public MAuditoryAttentionController auditory;

    /// <summary>Reference frame of the resting eyes. Must be a sibling of the neck, not one of its children.</summary>
    [Tooltip("Sibling of the neck aligned with the resting eye forward/up.")]
    public Transform neutralFrame;

    /// <summary>Yaw limits in degrees to the left and right of the neutral frame.</summary>
    [Range(0f, 45f)] public float left = 12f, right = 12f;

    /// <summary>Pitch limits in degrees above and below the neutral frame.</summary>
    [Range(0f, 30f)] public float up = 6f, down = 6f;

    /// <summary>Maximum angular speed (deg/s) while following the policy, and speed used to relax towards neutral.</summary>
    [Min(.1f)] public float maxSpeed = 25f, returnSpeed = 16f;

    /// <summary>Time constant (seconds) of the exponential smoothing applied to head commands.</summary>
    [Min(.01f)] public float smoothingSeconds = .12f;

    /// <summary>Angular error (degrees) under which the evaluator counts the reference as fixated.</summary>
    [Min(.1f)] public float fixationDegrees = 2f;

    /// <summary>Current head yaw (x) and pitch (y) in degrees relative to <see cref="NeutralFrame"/>.</summary>
    public Vector2 Angles { get; private set; }

    /// <summary>World rotation of the neutral eye frame.</summary>
    public Quaternion NeutralFrame => neutralFrame.rotation;

    /// <summary>Head angles that would look at the current reference or external focus.</summary>
    public Vector2 Goal { get; private set; }

    /// <summary>Angle (degrees) between the eye forward axis and the reference point.</summary>
    public float AngularError { get; private set; }

    /// <summary>Angle (degrees) between the eye forward axis and the reachable (clamped) goal direction.</summary>
    public float ReachableError { get; private set; }

    /// <summary>Number of physics steps in the episode in which the head ended outside its limits.</summary>
    public int LimitViolations { get; private set; }

    Agent rewardOwner;
    Vector2 velocity;
    MAttentionScenarios scenarios;
    MVisualInterest focus;
    Transform externalFocus;
    float focusSeconds;
    bool acquired, ready;
    readonly MVisualInterest[] candidates = new MVisualInterest[CandidateCount];

    /// <summary>Validates the calibrated eye/neck hierarchy and binds this controller to the rig and the reward owner.</summary>
    /// <param name="owner">Agent that receives the attention shaping reward.</param>
    /// <exception cref="InvalidOperationException">The rig, sensor or neutral frame are missing or wrongly parented.</exception>
    public void InitializeGaze(Agent owner)
    {
        rewardOwner = owner;
        if (!rig || !rig.enabled || !rig.neck || !vision ||
            !vision.eyes || !vision.animalRoot || !neutralFrame || neutralFrame.IsChildOf(rig.neck) ||
            !vision.eyes.IsChildOf(rig.head ? rig.head : rig.neck) ||
            (rig.head && !rig.head.IsChildOf(rig.neck)))
            throw new InvalidOperationException("Check head policy contract and calibrated eye/neck hierarchy.");
        rig.BindAttention(this);
        scenarios = GetComponent<MAttentionScenarios>();
        ready = true;
    }

    /// <summary>Returns bone control to the rig and stops applying head actions.</summary>
    public void Release()
    {
        if (rig) rig.ReleaseAttention(this);
        ready = false;
    }

    /// <summary>Centres the head and clears fixation statistics at the start of an episode.</summary>
    public void ResetGaze()
    {
        Angles = velocity = Goal = Vector2.zero;
        focus = null;
        acquired = false;
        focusSeconds = 0f;
        LimitViolations = 0;
        rig.UpdateAttentionBones();
        if (scenarios && scenarios.isActiveAndEnabled) scenarios.BeginEpisode();
    }

    /// <summary>Clamps yaw/pitch to the configured neck limits.</summary>
    Vector2 Bound(Vector2 angles) => new Vector2(Mathf.Clamp(angles.x, -left, right), Mathf.Clamp(angles.y, -down, up));

    /// <summary>Scales yaw/pitch to [-1, 1] using the limit on the side the angle points to.</summary>
    Vector2 Normalize(Vector2 angles) => new Vector2(
        angles.x / Mathf.Max(.01f, angles.x < 0f ? left : right),
        angles.y / Mathf.Max(.01f, angles.y < 0f ? down : up));

    /// <summary>Writes the gaze block of the joint observation vector (<see cref="LearnedObservationCount"/> values).</summary>
    /// <remarks>Visible candidates are sorted by distance; priority never decides which ones are admitted.</remarks>
    public void CollectObservations(VectorSensor sensor)
    {
        if (scenarios && scenarios.isActiveAndEnabled) scenarios.PrepareDecision();
        vision.ScanVisible();
        // Capacity is geometric; semantic priority never determines admission.
        Array.Clear(candidates, 0, candidates.Length);
        int count = 0;
        foreach (var point in vision.Detections)
        {
            int slot = count;
            float distance = (point.Position - vision.eyes.position).sqrMagnitude;
            while (slot > 0 && (candidates[slot - 1].Position - vision.eyes.position).sqrMagnitude > distance)
            {
                if (slot < candidates.Length) candidates[slot] = candidates[slot - 1];
                slot--;
            }
            if (slot < candidates.Length) candidates[slot] = point;
            count = Mathf.Min(count + 1, candidates.Length);
        }
        foreach (var point in candidates)
        {
            sensor.AddObservation(point ? 1f : 0f);
            float priority = point ? point.priority : 0f;
            sensor.AddObservation(priority / (10f + Mathf.Abs(priority)));
            sensor.AddObservation(point ? Normalize(Direction(point)) : Vector2.zero);
        }
        sensor.AddObservation(Normalize(Angles));
        sensor.AddObservation(velocity / Mathf.Max(.1f, Mathf.Max(maxSpeed, returnSpeed)));
    }

    /// <summary>Head angles (clamped to the limits) that would point the eyes at <paramref name="point"/>.</summary>
    Vector2 Direction(MVisualInterest point) => Bound(MVisualAttentionSensor.Angles(
        Quaternion.Inverse(NeutralFrame) * (point.Position - vision.eyes.position)));

    /// <summary>Head angles (clamped to the limits) that would look at <paramref name="point"/>.</summary>
    public Vector2 TargetAngles(MVisualInterest point) => Direction(point);

    /// <summary>Overrides the policy and smoothly tracks <paramref name="target"/>. Pass <c>null</c> to give control back.</summary>
    internal void SetExternalFocus(Transform target) => externalFocus = target;

    /// <summary>Moves the head back towards neutral at <see cref="returnSpeed"/> for one physics step.</summary>
    internal void RelaxLook()
    {
        if (!ready) return;
        Goal = Vector2.zero;
        UpdateFixation(Time.fixedDeltaTime, returnSpeed);
    }

    /// <summary>Moves <see cref="Angles"/> towards <see cref="Goal"/> with exponential smoothing and a speed cap.</summary>
    void UpdateFixation(float dt, float speed)
    {
        float blend = 1f - Mathf.Exp(-dt / Mathf.Max(.01f, smoothingSeconds));
        Vector2 previous = Angles;
        Angles = Vector2.MoveTowards(Angles, Vector2.Lerp(Angles, Goal, blend), speed * dt);
        velocity = (Angles - previous) / dt;
        rig.UpdateAttentionBones();
    }

    /// <summary>
    /// Training-only evaluator: picks the highest-priority available candidate (ties broken by the smallest
    /// head turn) as the fixation reference. The result is never an observation or a motor command.
    /// </summary>
    /// <returns><c>true</c> when a reference point exists.</returns>
    bool EvaluateReference()
    {
        MVisualInterest best = null;
        foreach (var point in candidates)
        {
            if (!point || !point.isActiveAndEnabled || !point.available) continue;
            if (!best || point.priority > best.priority ||
                (point.priority == best.priority && (Direction(point) - Angles).sqrMagnitude <
                 (Direction(best) - Angles).sqrMagnitude)) best = point;
        }
        if (best != focus) { focus = best; acquired = false; focusSeconds = 0f; }
        Goal = best ? Direction(best) : Vector2.zero;
        return best;
    }

    /// <summary>
    /// Applies the policy's normalized yaw and pitch velocity commands for one physics step and, while training,
    /// adds the attention shaping reward and TensorBoard statistics.
    /// </summary>
    /// <param name="yaw">Yaw velocity command in [-1, 1].</param>
    /// <param name="pitch">Pitch velocity command in [-1, 1].</param>
    public void Apply(float yaw, float pitch)
    {
        if (!ready) return;
        float dt = Time.fixedDeltaTime;
        if (externalFocus)
        {
            Goal = Bound(MVisualAttentionSensor.Angles(Quaternion.Inverse(NeutralFrame) *
                (externalFocus.position - vision.eyes.position)));
            UpdateFixation(dt, maxSpeed);
            return;
        }
        Vector2 command = new Vector2(SafeAction(yaw), SafeAction(pitch));
        bool visible = vision.Detections.Count > 0;
        if (!visible) Goal = Vector2.zero;
        float speed = Mathf.Max(.1f, maxSpeed);
        Vector2 oldVelocity = velocity;
        Vector2 requested = Vector2.Lerp(velocity, Vector2.ClampMagnitude(command, 1f) * speed,
            1f - Mathf.Exp(-dt / Mathf.Max(.01f, smoothingSeconds)));
        requested = Vector2.ClampMagnitude(requested, speed);
        Vector2 proposal = Angles + requested * dt;
        Vector2 next = Bound(proposal);
        float limitEffort = (proposal - next).magnitude / (speed * dt);
        velocity = (next - Angles) / dt;
        Angles = next;
        rig.UpdateAttentionBones();

        // Everything below is reward shaping and statistics; it only runs with a trainer connected.
        if (!Academy.Instance.IsCommunicatorOn) return;
        visible = EvaluateReference();
        Vector3 feasible = NeutralFrame * Quaternion.Euler(-Goal.y, Goal.x, 0f) * Vector3.forward;
        ReachableError = Vector3.Angle(vision.eyes.forward, feasible);
        AngularError = visible ? Vector3.Angle(vision.eyes.forward, focus.Position - vision.eyes.position) : ReachableError;
        float acceleration = (velocity - oldVelocity).magnitude / dt;
        if (Bound(Angles) != Angles) LimitViolations++;
        float relativeError = (Normalize(Goal) - Normalize(Angles)).magnitude;
        // Absolute holding cost: a return to a previously visited angle earns
        // no progress bonus. Re-evaluate against the current reachable goal.
        float visualWeight = auditory ? .08f * auditory.VisualRewardWeight : 1f;
        if (rewardOwner is ManateeLocomotionAgentBase locomotion)
            visualWeight *= locomotion.AttentionTrainingRewardScale;
        rewardOwner.AddReward(visualWeight * dt * ((auditory ? 0f : 1f) - Mathf.Min(2f, relativeError) - .08f * velocity.magnitude / speed -
            .04f * Mathf.Min(2f, acceleration * smoothingSeconds / speed) - .15f * limitEffort));
        var stats = Academy.Instance.StatsRecorder;
        stats.Add("Attention/ReachableErrorDeg", ReachableError);
        stats.Add("Attention/AccelerationDegS2", acceleration);
        stats.Add("Attention/LimitEffort", limitEffort);
        stats.Add("Attention/LimitViolations", LimitViolations);
        if (visible)
        {
            focusSeconds += dt;
            stats.Add("Attention/RawErrorDeg", AngularError);
            bool fixedOnGoal = ReachableError <= fixationDegrees;
            stats.Add("Attention/WithinReachableTolerance", fixedOnGoal ? 1f : 0f);
            if (!acquired && fixedOnGoal)
            {
                acquired = true;
                stats.Add("Attention/FirstFixationSeconds", focusSeconds);
            }
        }
        else stats.Add("Attention/RestErrorDeg", ReachableError);
    }

    /// <summary>Replaces NaN with zero and clamps an action to [-1, 1].</summary>
    static float SafeAction(float value) => float.IsNaN(value) ? 0f : Mathf.Clamp(value, -1f, 1f);

    void OnDisable() => Release();
}
