using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.MLAgents.Policies;
using Unity.InferenceEngine;

/// <summary>
/// Starts the legacy proximity-attention course and assigns offline models to its active rig after Play begins.
/// </summary>
[InitializeOnLoad]
public static class MAttentionCourseSetup
{
    const string Pending = "Manatee.AttentionCourse.Pending";
    const string ScenePath = "Assets/Manatee/Scenes/04_ProximityAttentionTraining.unity";
    const string Menu = "Manatee/Legacy/Proximity attention/Test the visual attention course";

    static MAttentionCourseSetup() => EditorApplication.playModeStateChanged += OnPlayState;

    [MenuItem(Menu, true)]
    static bool Available() => !EditorApplication.isPlayingOrWillChangePlaymode &&
        AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);

    [MenuItem(Menu)]
    static void Open()
    {
        if (SceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        SessionState.SetBool(Pending, true);
        EditorApplication.EnterPlaymode();
    }

    static void OnPlayState(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(Pending, false)) return;
        if (state == PlayModeStateChange.EnteredEditMode) SessionState.EraseBool(Pending);
        if (state != PlayModeStateChange.EnteredPlayMode) return;
        SessionState.EraseBool(Pending);
        foreach (var agent in Object.FindObjectsByType<MObstacleAvoidanceAgent>(FindObjectsSortMode.None))
        {
            if (!agent.gaze || agent.gameObject.scene.path != ScenePath || !agent.targetSpawnBox) continue;
            var body = agent.GetComponent<BehaviorParameters>();
            var head = agent.gaze.GetComponent<BehaviorParameters>();
            if (!body.Model) body.Model = AssetDatabase.LoadAssetAtPath<ModelAsset>(agent.CombinedPolicy ?
                "Assets/Manatee/MLAgents/Models/ManateeLearnedAttention.onnx" :
                "Assets/Manatee/MLAgents/Models/ManateeObstacleAvoidance.onnx");
            body.BehaviorType = BehaviorType.InferenceOnly;
            head.BehaviorType = head.Model ? BehaviorType.InferenceOnly : BehaviorType.HeuristicOnly;
            agent.gaze.gameObject.AddComponent<MAttentionTestCourse>().Initialize(agent, !head.Model && !agent.CombinedPolicy);
            return;
        }
        Debug.LogError("Scene 04 needs an active arena with a gaze agent.");
    }
}
