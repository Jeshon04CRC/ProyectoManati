using UnityEditor;
using UnityEngine;

/// <summary>
/// Displays episode progress, capture rates and the path of the current metrics CSV.
/// </summary>
[CustomEditor(typeof(MLocomotionMetrics))]
public class MLocomotionMetricsEditor : Editor
{
    /// <summary>Repaints continuously in Play mode so the numbers stay live.</summary>
    public override bool RequiresConstantRepaint() => Application.isPlaying;
    /// <summary>Draws the default fields plus the live episode metrics.</summary>
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var metrics = (MLocomotionMetrics)target;
        var agent = metrics.GetComponent<ManateeLocomotionAgentBase>();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Episode metrics", EditorStyles.boldLabel);
        if (agent) EditorGUILayout.LabelField("Current episode",
            $"{agent.CurrentEpisodeSeconds:F2} s | reward {agent.CurrentEpisodeReward:F3}");
        EditorGUILayout.LabelField("Captures / completed",
            $"{metrics.SuccessfulEpisodeCount} / {metrics.FinishedEpisodeCount} ({metrics.SuccessRate:P1})");
        EditorGUILayout.HelpBox("Captured means target contact. Timeout means time expired. TooFar means distance exceeded the limit. Interrupted means the agent was disabled. The success rate excludes interrupted episodes.", MessageType.Info);
        if (!string.IsNullOrEmpty(metrics.MetricsCsvPath))
        {
            EditorGUILayout.LabelField("CSV for this session");
            EditorGUILayout.SelectableLabel(metrics.MetricsCsvPath, EditorStyles.textField, GUILayout.Height(36f));
        }
        serializedObject.Update();
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.PropertyField(serializedObject.FindProperty("groups"),
                new GUIContent("Results by height and movement (entire session)"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("recentEpisodes"),
                new GUIContent("History (last 30 episodes)"), true);
        }
    }
}
