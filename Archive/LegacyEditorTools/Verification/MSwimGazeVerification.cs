using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.MLAgents;
using Unity.MLAgents.Policies;

/// <summary>
/// Checks the historical seven-action swim and gaze policy using fixed sightlines and a passing-interest test.
/// </summary>
[InitializeOnLoad]
public static class MSwimGazeVerification
{
    const string ScenePath = "Assets/Manatee/Scenes/01_LocomotionTraining.unity";
    const string Pending = "Manatee.VerifySceneOneGaze";
    const string Menu = "Manatee/Legacy/Visual attention/Verify seven-action swim and gaze";
    static MObstacleAvoidanceAgent swimmer;
    static Transform target;
    static MVisualInterest interest;
    static Vector3 startPoint, startBody, originalTarget;
    static float startTime;
    static bool looked;
    static int probe;
    static MAttentionScenarios presentation;
    static RigidbodyConstraints originalConstraints;
    static MVisualInterest expected;

    static MSwimGazeVerification() => EditorApplication.playModeStateChanged += OnMode;

    static bool UsesLegacyPolicy(Scene scene) => scene.GetRootGameObjects()
        .SelectMany(root => root.GetComponentsInChildren<MObstacleAvoidanceAgent>(true))
        .Select(agent => agent.GetComponent<BehaviorParameters>())
        .Any(behavior => behavior && behavior.Model &&
            behavior.BehaviorName == "ManateeLearnedAttention" &&
            behavior.BrainParameters.ActionSpec.NumContinuousActions == 7);

    [MenuItem(Menu, true)]
    static bool CanRun()
    {
        var scene = SceneManager.GetActiveScene();
        return !EditorApplication.isPlayingOrWillChangePlaymode && scene.path == ScenePath && UsesLegacyPolicy(scene);
    }

    [MenuItem(Menu)]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode ||
            !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(ScenePath);
        if (!UsesLegacyPolicy(scene))
            throw new InvalidOperationException("This verification requires the legacy seven-action ManateeLearnedAttention scene. Use the scene 01 joint policy verification with the current model.");
        SessionState.SetBool(Pending, true);
        EditorApplication.EnterPlaymode();
    }

    static void OnMode(PlayModeStateChange mode)
    {
        if (mode != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending,false)) return;
        SessionState.SetBool(Pending,false);
        swimmer = null;
        looked = false;
        probe = 0;
        EditorApplication.update += Tick;
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) { EditorApplication.update -= Tick; return; }
        try
        {
            if (Time.fixedTime < .4f) return;
            if (!swimmer)
            {
                var animals = UnityEngine.Object.FindObjectsByType<MObstacleAvoidanceAgent>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                if (animals.Length != 4 || animals.Any(a => a.transform.root.GetComponentsInChildren<Agent>(true).Length != 1))
                    throw new Exception("Expected one configured agent per arena.");
                foreach (var animal in animals)
                {
                    var p = animal.GetComponent<BehaviorParameters>();
                    if (!p.Model || p.BehaviorName != "ManateeLearnedAttention" ||
                        p.BrainParameters.ActionSpec.NumContinuousActions != 7 ||
                        (animal.isActiveAndEnabled && animal.StepCount == 0))
                        throw new Exception("Invalid joint policy on " + animal.transform.root.name);
                }
                swimmer = animals.Single(a => a.transform.root.name == "Locomotion");
                if (!swimmer.isActiveAndEnabled) throw new Exception("Enable the Locomotion arena to run the swimming test.");
                var gaze = swimmer.gaze;
                presentation = gaze.GetComponent<MAttentionScenarios>();
                presentation.enabled = false;
                interest = presentation.points[0];
                target = swimmer.trainingTarget;
                swimmer.ConfigureEvaluation(target);
                startBody = swimmer.Motor.Body.position;
                originalTarget = startBody + swimmer.transform.forward * 9f;
                target.position = originalTarget;
                swimmer.SetEvaluationRunning(true);
                originalConstraints = swimmer.Motor.Body.constraints;
                swimmer.Motor.Body.constraints = RigidbodyConstraints.FreezeAll;
                SetProbe();
                return;
            }
            if (probe < 5)
            {
                if (Time.fixedTime - startTime < 2.8f) return;
                var gaze = swimmer.gaze;
                Vector3 goal = expected ? expected.Position - gaze.vision.eyes.position :
                    gaze.NeutralFrame * Vector3.forward;
                float error = Vector3.Angle(gaze.vision.eyes.forward, goal);
                int expectedCount = probe < 2 ? 2 : probe < 4 ? 1 : 0;
                if (gaze.vision.Detections.Count != expectedCount ||
                    (expected && !gaze.vision.Detections.Contains(expected)) || error > 4f)
                    throw new Exception($"Gaze probe {probe+1}: eye error {error:F2} degrees, " +
                        $"visible {gaze.vision.Detections.Count}/{expectedCount}.");
                Debug.Log($"PASS learned gaze probe {probe+1}: eye error {error:F2} degrees.");
                probe++;
                if (probe < 5) { SetProbe(); return; }
                swimmer.Motor.Body.constraints = originalConstraints;
                presentation.screen.SetActive(false);
                presentation.points[1].gameObject.SetActive(false);
                startPoint = gaze.vision.eyes.position + gaze.NeutralFrame *
                    (Quaternion.Euler(0, 22, 0) * Vector3.forward * 3.5f);
                interest.transform.position = startPoint;
                interest.gameObject.SetActive(true);
                Physics.SyncTransforms();
                startTime = Time.fixedTime;
                return;
            }
            if (swimmer.trainingTarget != target || Vector3.Distance(target.position, originalTarget) > .001f ||
                Vector3.Distance(interest.transform.position, startPoint) > .001f)
                throw new Exception("Target or world-space interest changed.");
            looked |= swimmer.gaze.vision.Detections.Contains(interest) && swimmer.gaze.Angles.x > 2f;
            float progress = Vector3.Distance(startBody, originalTarget) - Vector3.Distance(swimmer.Motor.Body.position, originalTarget);
            if (looked && progress > 4.5f && swimmer.EvaluationContact &&
                Vector3.Dot(swimmer.Motor.Body.position-startPoint, originalTarget-startBody) > 0)
            {
                Debug.Log($"PASS unified gaze: four agents; lateral fixation; passed stationary interest; reached TrainingTarget with {progress:F2} m progress.");
                Finish(0);
            }
            else if (Time.fixedTime - startTime > 28f)
                throw new Exception($"Did not pass stimulus: fixation={looked}, target progress={progress:F2} m.");
        }
        catch (Exception e) { Debug.LogException(e); Finish(1); }
    }

    static void SetProbe()
    {
        var gaze = swimmer.gaze;
        Vector3 origin = gaze.vision.eyes.position;
        var left = presentation.points[0];
        var right = presentation.points[1];
        left.transform.position = origin + gaze.NeutralFrame * Quaternion.Euler(0,-9,0) * Vector3.forward * 5;
        right.transform.position = origin + gaze.NeutralFrame * Quaternion.Euler(0,9,0) * Vector3.forward * 5;
        bool preferLeft = probe == 0 || probe == 3;
        left.priority = preferLeft ? 10 : 2;
        right.priority = preferLeft ? 2 : 10;
        left.gameObject.SetActive(probe < 3);
        right.gameObject.SetActive(probe != 4);
        presentation.screen.transform.SetPositionAndRotation((origin + right.transform.position) * .5f, gaze.NeutralFrame);
        presentation.screen.SetActive(probe == 2);
        expected = probe == 4 ? null : (probe == 1 || probe == 3 ? right : left);
        Physics.SyncTransforms();
        startTime = Time.fixedTime;
    }

    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}
