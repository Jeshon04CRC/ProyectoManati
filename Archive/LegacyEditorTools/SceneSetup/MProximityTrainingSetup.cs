using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

/// <summary>
/// Configures the legacy separate swim and attention policies while protecting the joint policy in scene 01.
/// </summary>
public static class MProximityTrainingSetup
{
    const string ScenePath = "Assets/Manatee/Scenes/04_ProximityAttentionTraining.unity";
    const string Menu = "Manatee/Legacy/Proximity attention/";

    [MenuItem(Menu + "Train descent and gait")]
    static void TrainMovement() => Configure(true);

    [MenuItem(Menu + "Train visual attention")]
    static void TrainAttention() => Configure(false);

    [MenuItem(Menu + "Train descent and gait", true)]
    [MenuItem(Menu + "Train visual attention", true)]
    static bool CanConfigure() => !EditorApplication.isPlayingOrWillChangePlaymode &&
        SceneManager.GetActiveScene().path == ScenePath;

    const string FirstScene = "Assets/Manatee/Scenes/01_LocomotionTraining.unity";
    const string FirstMenu = "Manatee/Scene 01 training/";

    [MenuItem(FirstMenu + "Train descent and gait")]
    static void TrainFirstSceneMovement() => Configure(true);

    [MenuItem(FirstMenu + "Restore learned gaze")]
    static void RestoreFirstSceneAttention() => Configure(false);

    [MenuItem(FirstMenu + "Train descent and gait", true)]
    [MenuItem(FirstMenu + "Restore learned gaze", true)]
    static bool CanConfigureFirstScene() => !EditorApplication.isPlayingOrWillChangePlaymode &&
        SceneManager.GetActiveScene().path == FirstScene && !HasJointSetup();

    static bool HasJointSetup()
    {
        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            if (root.GetComponentInChildren<MAuditoryTrainingSetup>(true)) return true;
        return false;
    }

    static void Configure(bool movement)
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.path == FirstScene && HasJointSetup())
            throw new System.InvalidOperationException("Scene 01 uses the joint ManateeLocomotionAudioVisual policy.");
        var swimModel = AssetDatabase.LoadAssetAtPath<Unity.InferenceEngine.ModelAsset>(
            "Assets/Manatee/MLAgents/Models/ManateeLearnedAttention.onnx");
        if (!movement && !swimModel) throw new System.InvalidOperationException("The swim model is missing.");

        foreach (var root in scene.GetRootGameObjects())
        foreach (var agent in root.GetComponentsInChildren<MObstacleAvoidanceAgent>(true))
        {
            if (!agent.gaze) continue;
            var swim = agent.GetComponent<BehaviorParameters>();
            var head = agent.gaze.GetComponent<BehaviorParameters>();
            Undo.RecordObjects(new UnityEngine.Object[] {agent, swim}, "Configure training");
            if (head) Undo.RecordObject(head, "Configure training");
            if (scene.path == FirstScene)
            {
                Undo.RecordObject(agent.motor, "Configure descent");
                agent.trainFloorApproach = movement;
                agent.motor.descentForceMultiplier = movement ? 1.25f : 1f;
            }
            agent.separateHeadPolicy = movement;
            swim.BrainParameters.VectorObservationSize = agent.ObservationCount;
            swim.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(movement ? 5 : 7);
            swim.BehaviorType = BehaviorType.Default;
            swim.Model = movement ? null : swimModel;
            swim.BehaviorName = movement ? "ManateeObstacleAvoidance" : "ManateeLearnedAttention";
            if (!movement && scene.path != FirstScene) swim.BehaviorType = BehaviorType.InferenceOnly;
            if (head) head.BehaviorType = movement ? (head.Model ? BehaviorType.InferenceOnly : BehaviorType.HeuristicOnly)
                : BehaviorType.Default;
        }
        EditorSceneManager.MarkSceneDirty(scene);
    }
}
