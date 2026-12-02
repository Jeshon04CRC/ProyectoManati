using UnityEditor;
using UnityEngine;

/// <summary>
/// Custom Inspector for every manatee agent: live spawn coverage, target band and swim-motor diagnostics.
/// </summary>
[CustomEditor(typeof(ManateeLocomotionAgentBase), true)]
public class ManateeLocomotionAgentEditor : Editor
{
    /// <summary>Repaints continuously in Play mode so the numbers stay live.</summary>
    public override bool RequiresConstantRepaint() => Application.isPlaying;

    /// <summary>Draws the default fields plus spawn, band and motor diagnostics.</summary>
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var agent = (ManateeLocomotionAgentBase)target;
        if (agent.targetSpawnBox)
            EditorGUILayout.HelpBox("Spawn volume uses the box collider. Balanced Height Sampling applies lower, middle and upper quotas. Lesson stages and the legacy Min/Max Distance settings do not shrink the box.", MessageType.Info);
        if (agent.balancedHeightSampling)
        {
            EditorGUILayout.LabelField("Lower / middle / upper spawns",
                $"{agent.LowerSpawnCount} / {agent.MiddleSpawnCount} / {agent.UpperSpawnCount}");
            EditorGUILayout.LabelField("Current band (0 lower, 1 middle, 2 upper)", agent.CurrentHeightBand.ToString());
        }
        if (!string.IsNullOrEmpty(agent.SpawnRejections)) EditorGUILayout.HelpBox(agent.SpawnRejections, MessageType.Info);
        if (!string.IsNullOrEmpty(agent.SpawnStatus))
            EditorGUILayout.HelpBox(agent.SpawnStatus + " | attempts: " + agent.LastSpawnAttempts, MessageType.Info);
        if (agent.targetSpawnBox && !agent.spawnWaterVolume)
            EditorGUILayout.HelpBox("Without a water volume, place the entire spawn box underwater. The spawn logic cannot determine the surface from its rendering material.", MessageType.Info);
        if (Application.isPlaying && agent.Motor)
        {
            if (agent.targetSpawnBox && GUILayout.Button("Audit 60 positions per band without moving the target"))
                AuditBands(agent);
            var motor = agent.Motor;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live vertical movement diagnostics", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Stage (0 front, 1 vertical, 2 sides, 3 combined)", agent.CurrentTrainingStage.ToString());
            var behavior = agent.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
            if (behavior)
                EditorGUILayout.LabelField("Behavior Type", behavior.BehaviorType.ToString());
            if (agent.trainingTarget && motor.Body)
            {
                Vector3 delta = agent.trainingTarget.position - motor.Body.position;
                EditorGUILayout.LabelField("Remaining height / horizontal distance",
                    $"{delta.y:F2} m / {Vector3.ProjectOnPlane(delta, Vector3.up).magnitude:F2} m");
            }
            EditorGUILayout.LabelField("Commanded / filtered vertical input", $"{motor.Request.w:F3} / {motor.Smooth.w:F3}");
            EditorGUILayout.LabelField("Vertical flipper input / stroke wave", $"{motor.FlipperVertical:F3} / {motor.FlipperWave:F3}");
            if (motor.Body)
                EditorGUILayout.LabelField("Actual vertical speed", $"{motor.Body.linearVelocity.y:F3} m/s");
            EditorGUILayout.LabelField("Bottom support", $"{motor.BottomBlend:P0}");
            EditorGUILayout.HelpBox("Positive input ascends and negative input descends. A late input suggests a policy issue. Early input with low speed across several strokes points to vertical force or bottom support.", MessageType.Info);
        }
    }

    /// <summary>Samples the spawn box offline and reports how many valid points each height band has.</summary>
    static void AuditBands(ManateeLocomotionAgentBase agent)
    {
        var randomState = Random.state;
        var report = new System.Text.StringBuilder("Spawn audit (0 lower / 1 middle / 2 upper):\n");
        try
        {
            Random.InitState(187);
            for (int band = 0; band < 3; band++)
            {
                int valid = 0;
                float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
                string rejected = "";
                for (int i = 0; i < 60; i++)
                {
                    if (!agent.TrySampleHeightBand(agent.Motor.Body.position, band, out Vector3 point))
                    { rejected = agent.SpawnRejections; continue; }
                    valid++;
                    minY = Mathf.Min(minY, point.y); maxY = Mathf.Max(maxY, point.y);
                }
                report.AppendLine($"Band {band}: {valid}/60 valid; world Y {minY:F2}..{maxY:F2}. {rejected}");
            }
        }
        finally { Random.state = randomState; }
        Debug.Log(report.ToString(), agent);
    }
}
