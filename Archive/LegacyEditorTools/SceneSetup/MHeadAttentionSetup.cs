using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Opens or provisions the standalone visual-attention training scene and installs a separate gaze agent on a compatible rig.
/// </summary>
public static class MHeadAttentionSetup
{
    public const string ScenePath = "Assets/Manatee/Scenes/04_VisualAttention.unity";
    const string Source = "Assets/Manatee/Scenes/02_LocomotionTesting.unity";
    const string OpenMenu = "Manatee/Legacy/Visual attention/Open standalone training scene";

    /// <summary>Starts the saved standalone training environment in an editor batch session.</summary>
    public static void TrainBatch()
    {
        RequireTrainingScene();
        EditorSceneManager.OpenScene(ScenePath);
        EditorApplication.EnterPlaymode();
    }

    internal static bool HasTrainingScene() => AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);

    internal static void RequireTrainingScene()
    {
        if (!HasTrainingScene())
            throw new InvalidOperationException("Restore the standalone visual-attention scene before running this legacy workflow: " + ScenePath);
    }

    [MenuItem(OpenMenu, true)]
    static bool CanOpen() => !EditorApplication.isPlayingOrWillChangePlaymode && HasTrainingScene();

    [MenuItem(OpenMenu)]
    public static void Open()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        RequireTrainingScene();
        EditorSceneManager.OpenScene(ScenePath);
    }

    /// <summary>Creates the standalone fixture from the original locomotion comparison scene.</summary>
    public static void Create()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath))
            throw new InvalidOperationException("The attention scene already exists.");
        Scene scene = EditorSceneManager.OpenScene(Source);
        var agents = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Agent>(true)).ToArray();
        var swimmer = agents.OfType<MLocomotionAgent>().SingleOrDefault(a =>
            a.GetComponent<BehaviorParameters>().BehaviorType == BehaviorType.InferenceOnly &&
            a.GetComponent<BehaviorParameters>().Model);
        if (!swimmer)
            throw new InvalidOperationException("Fixture creation requires the original scene 02 comparison rig with an inference-only MLocomotionAgent.");
        foreach (var root in scene.GetRootGameObjects())
            foreach (var comparison in root.GetComponentsInChildren<ManateeComparisonManager>(true))
                comparison.enabled = false;
        foreach (var agent in agents)
            if (agent != swimmer) agent.gameObject.SetActive(false);
        foreach (var listener in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<AudioListener>(true)))
            listener.enabled = false;
        swimmer.GetComponent<MLocomotionMetrics>().enabled = true;
        var rig = swimmer.GetComponentsInChildren<MGazeVisual>(true).Single();
        var head = Install(rig);
        var environment = new GameObject("Attention training stimuli");
        var trials = head.gameObject.AddComponent<MAttentionScenarios>();
        trials.vision = head.vision;
        trials.neutralFrame = head.neutralFrame;
        trials.points = new MVisualInterest[3];
        for (int i = 0; i < trials.points.Length; i++)
        {
            var go = Stimulus(environment.transform, PrimitiveType.Sphere, "Interest " + (char)('A'+i));
            go.transform.localScale = Vector3.one * .16f;
            var point = go.AddComponent<MVisualInterest>();
            point.visibilityCollider = go.GetComponent<Collider>();
            point.visualPoint = go.transform;
            point.priority = MAttentionScenarios.StagePriority(i);
            point.tieOrder = i;
            trials.points[i] = point;
        }
        trials.screen = Stimulus(environment.transform, PrimitiveType.Cube, "Visual occluder");
        trials.screen.layer = LayerMask.NameToLayer("Obstacle");
        trials.screen.transform.localScale = new Vector3(.25f, .45f, .12f);
        if (!EditorSceneManager.SaveScene(scene, ScenePath)) throw new InvalidOperationException("Could not save attention scene.");
        Debug.Log("Attention scene created. Rig " + rig.neck.name + ", optional head " +
            (rig.head ? rig.head.name : "(empty)") + ", swimmer " + swimmer.GetComponent<BehaviorParameters>().Model.name);
    }

    static GameObject Stimulus(Transform parent, PrimitiveType type, string name)
    {
        var obj = GameObject.CreatePrimitive(type);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.layer = 2;
        obj.GetComponent<Collider>().isTrigger = true;
        obj.SetActive(false);
        return obj;
    }

    [MenuItem("Manatee/Visual attention/Install on selected gaze rig")]
    public static void InstallSelected()
    {
        var rig = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<MGazeVisual>() : null;
        if (!rig) throw new InvalidOperationException("Select the GameObject containing MGazeVisual.");
        var head = Install(rig);
        Selection.activeGameObject = head.gameObject;
        EditorSceneManager.MarkSceneDirty(head.gameObject.scene);
    }

    static MHeadAttentionAgent Install(MGazeVisual rig)
    {
        if (!rig.motor || !rig.neck || !rig.neck.parent ||
            rig.motor.GetComponentInChildren<MHeadAttentionAgent>(true))
            throw new InvalidOperationException("Check motor, neck and existing head policy.");
        var tip = rig.head ? rig.head : rig.neck;
        if (!tip.IsChildOf(rig.neck) || rig.neck.GetComponentInChildren<Rigidbody>(true) ||
            rig.neck.GetComponentInChildren<Collider>(true))
            throw new InvalidOperationException("The gaze rig must be a visual-only neck/head chain.");
        var host = new GameObject("Head attention policy");
        host.transform.SetParent(rig.motor.transform, false);
        Transform frame = new GameObject("Neutral gaze frame").transform;
        frame.SetParent(rig.neck.parent, false);
        frame.SetPositionAndRotation(tip.position, rig.motor.transform.rotation);
        Transform eyes = new GameObject("Eye origin").transform;
        eyes.SetParent(tip, false);
        eyes.SetPositionAndRotation(tip.position, frame.rotation);

        var vision = host.AddComponent<MVisualAttentionSensor>();
        vision.animalRoot = rig.motor.transform;
        vision.eyes = eyes;
        vision.opaqueTriggerLayers = LayerMask.GetMask("Obstacle");
        var behavior = host.AddComponent<BehaviorParameters>();
        behavior.BehaviorName = "ManateeHeadAttention";
        behavior.Model = AssetDatabase.LoadAssetAtPath<Unity.InferenceEngine.ModelAsset>(
            "Assets/Manatee/MLAgents/Models/ManateeHeadAttention.onnx");
        behavior.BrainParameters.VectorObservationSize = MHeadAttentionAgent.ObservationCount;
        behavior.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(2);
        behavior.UseChildSensors = behavior.UseChildActuators = false;
        behavior.DeterministicInference = true;
        var agent = host.AddComponent<MHeadAttentionAgent>();
        agent.rig = rig;
        agent.neutralFrame = frame;
        agent.vision = vision;
        agent.left = agent.right = Mathf.Clamp(rig.totalYawLimit, 0f, 45f);
        agent.up = agent.down = Mathf.Clamp(rig.totalPitchLimit, 0f, 30f);
        agent.MaxStep = 1000;
        var requester = host.AddComponent<DecisionRequester>();
        requester.DecisionPeriod = 5;
        requester.TakeActionsBetweenDecisions = true;
        return agent;
    }
}
