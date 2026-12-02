using System;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>Adapts the shared gaze controller to the standalone policy with seven observations and two continuous actions.</summary>
[DisallowMultipleComponent]
public sealed class MHeadAttentionAgent : Agent
{
    public const int ObservationCount = 7;
    public MGazeVisual rig;
    public MVisualAttentionSensor vision;
    [Tooltip("Sibling of the neck aligned with the resting eye forward/up.")]
    public Transform neutralFrame;
    [Range(0f,45f)] public float left = 12f, right = 12f;
    [Range(0f,30f)] public float up = 6f, down = 6f;
    [Min(.1f)] public float maxSpeed = 25f, returnSpeed = 16f;
    [Min(.01f)] public float smoothingSeconds = .12f;
    [Min(.1f)] public float fixationDegrees = 2f;
    MHeadGazeController gaze;
    public Vector2 Angles => gaze.Angles;
    public Vector2 Goal => gaze.Goal;
    public Quaternion NeutralFrame => neutralFrame.rotation;
    public float ReachableError => gaze.ReachableError;
    public int LimitViolations => gaze.LimitViolations;

    public override void Initialize()
    {
        var brain = GetComponent<BehaviorParameters>().BrainParameters;
        if (brain.VectorObservationSize != ObservationCount || brain.ActionSpec.NumContinuousActions != 2 ||
            brain.ActionSpec.NumDiscreteActions != 0) throw new InvalidOperationException("Expected a 7/2 head policy.");
        if (!gaze) gaze = gameObject.AddComponent<MHeadGazeController>();
        gaze.rig = rig;
        gaze.vision = vision;
        gaze.neutralFrame = neutralFrame;
        gaze.left = left;
        gaze.right = right;
        gaze.up = up;
        gaze.down = down;
        gaze.maxSpeed = maxSpeed;
        gaze.returnSpeed = returnSpeed;
        gaze.smoothingSeconds = smoothingSeconds;
        gaze.fixationDegrees = fixationDegrees;
        gaze.InitializeGaze(this);
        if (!GetComponent<MAttentionScenarios>()) MaxStep = 0;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        if (gaze) gaze.Release();
    }

    public override void OnEpisodeBegin() => gaze.ResetGaze();
    public override void CollectObservations(VectorSensor sensor) => gaze.CollectObservations(sensor);
    public override void OnActionReceived(ActionBuffers actions) =>
        gaze.Apply(actions.ContinuousActions[0], actions.ContinuousActions[1]);

    // Offline preview without a model issues neutral commands; it never aims at the target.
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        a[0] = a[1] = 0f;
    }
}
