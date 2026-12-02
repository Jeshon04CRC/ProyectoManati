using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>Selects visual focus from persistent candidate slots with a minimum hold time and a switching cost.</summary>
[DisallowMultipleComponent]
public sealed class MProximityAttentionAgent : Agent
{
    public const int Capacity = MHeadGazeController.CandidateCount;
    public MHeadGazeController gaze;
    public BoxCollider arena;
    [Min(0f)] public float minimumHoldSeconds = .65f;
    [Min(0f)] public float switchCost = .18f;

    readonly MVisualInterest[] slots = new MVisualInterest[Capacity];
    public MVisualInterest Focus { get; private set; }
    BehaviorParameters behavior;
    public bool ControlsGaze
    {
        get
        {
            if (!isActiveAndEnabled) return false;
            if (!behavior) behavior = GetComponent<BehaviorParameters>();
            if (behavior.BehaviorType == BehaviorType.HeuristicOnly) return DemoSelection;
            return behavior.Model || (behavior.BehaviorType == BehaviorType.Default && Academy.Instance.IsCommunicatorOn);
        }
    }
    public bool DemoSelection { get; set; }
    float selectedAt;
    bool Locked => Focus && Time.fixedTime - selectedAt < minimumHoldSeconds;

    public void ClearFocus()
    {
        Focus = null;
        gaze.vision.Track(null);
    }

    public override void OnEpisodeBegin() => ClearFocus();

    /// <summary>Reuses candidate slots across decisions while the same objects remain visible.</summary>
    public override void CollectObservations(VectorSensor sensor)
    {
        var vision = gaze.vision;
        var scenarios = gaze.GetComponent<MAttentionScenarios>();
        if (scenarios && scenarios.isActiveAndEnabled) scenarios.PrepareDecision();
        vision.ScanVisible();
        var visible = vision.Detections;
        for (int i = 0; i < slots.Length; i++)
        {
            bool found = false;
            foreach (var point in visible)
                if (slots[i] == point) { found = true; break; }
            if (!found) slots[i] = null;
        }
        foreach (var point in visible)
        {
            if (!arena.bounds.Contains(point.Position) || System.Array.IndexOf(slots, point) >= 0) continue;
            int index = System.Array.IndexOf(slots, null);
            if (index < 0) break;
            slots[index] = point;
        }
        if (!Focus || System.Array.IndexOf(slots, Focus) < 0) ClearFocus();
        foreach (var point in slots)
        {
            sensor.AddObservation(point ? 1f : 0f);
            sensor.AddObservation(point ? Distance(point) : 0f);
            sensor.AddObservation(point ? MVisualAttentionSensor.Angles(vision.eyes.InverseTransformDirection(
                point.Position - vision.eyes.position)) / 90f : Vector2.zero);
            sensor.AddObservation(point ? point.priority / (10f + Mathf.Abs((float)point.priority)) : 0f);
            sensor.AddObservation(point && point == Focus);
        }
        sensor.AddObservation(Focus ? Mathf.Clamp01((Time.fixedTime - selectedAt) / Mathf.Max(.1f, minimumHoldSeconds * 3f)) : 0f);
    }

    float Distance(MVisualInterest point) => Mathf.Clamp01(Vector3.Distance(point.Position,
        gaze.vision.eyes.position) / gaze.vision.range);

    /// <summary>Masks empty focus slots and keeps the selected focus locked during its minimum hold time.</summary>
    public override void WriteDiscreteActionMask(IDiscreteActionMask mask)
    {
        if (Locked) mask.SetActionEnabled(0, 0, false);
        for (int i = 0; i < slots.Length; i++)
            if (!slots[i] || (Locked && slots[i] != Focus)) mask.SetActionEnabled(0, i + 1, false);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        int action = actions.DiscreteActions[0];
        var next = action == 0 ? null : slots[action - 1];
        if (Locked) next = Focus;
        if (next != Focus)
        {
            if (Focus) AddReward(-switchCost);
            Focus = next;
            selectedAt = Time.fixedTime;
        }
        gaze.vision.Track(Focus);
        if (!Focus)
        {
            AddReward(System.Array.Exists(slots, p => p) ? -.08f : .1f);
            return;
        }
        float alignment = Mathf.Clamp01(1f - Vector2.Distance(gaze.Angles, gaze.TargetAngles(Focus)) / 20f);
        float priority = Focus.priority / (10f + Mathf.Abs((float)Focus.priority));
        AddReward(.08f + .32f * (1f - Distance(Focus)) + .85f * priority + .14f * alignment);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var actions = actionsOut.DiscreteActions;
        actions[0] = 0;
        if (!DemoSelection) return;
        float best = float.NegativeInfinity;
        for (int i = 0; i < slots.Length; i++)
        {
            var point = slots[i];
            if (!point || (Locked && point != Focus)) continue;
            float score = 1f - Distance(point) + point.priority * .05f + (point == Focus ? .12f : 0f);
            if (score <= best) continue;
            best = score;
            actions[0] = i + 1;
        }
    }
}
