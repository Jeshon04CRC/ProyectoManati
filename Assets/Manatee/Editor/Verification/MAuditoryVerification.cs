using System;
using Unity.MLAgents.Policies;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Editor check for the hearing channel: verifies acoustic range and attenuation offline, then (menu
/// <c>Manatee/Scene 01 training/Verify joint policy in Play mode</c>) opens scene 01 and validates the joint
/// policy's 76-observation / 8-action contract while playing.
/// </summary>
[InitializeOnLoad]
public static class MAuditoryVerification
{
    /// <summary>Frames waited during the live check.</summary>
    static int ticks;
    /// <summary>Resumes a pending live check after the domain reload of entering Play mode.</summary>
    static MAuditoryVerification()
    {
        if (SessionState.GetBool("Manatee.AuditoryVerification", false)) EditorApplication.update += Poll;
    }
    /// <summary>Runs the offline acoustic checks (also usable from batch mode).</summary>
    public static void Run()
    {
        try
        {
            EditorSceneManager.OpenScene("Assets/Manatee/Scenes/01_LocomotionTraining.unity");
            SessionState.SetBool("Manatee.AuditoryVerification", true);
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
            EditorApplication.isPlaying = true;
        }
        catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
    }

    /// <summary>Builds temporary emitters and checks audibility, loudness and scoping.</summary>
    static void VerifyAcoustics()
    {
        var origin = new GameObject("Hearing test");
        var sourceObject = new GameObject("Acoustic test source");
        try
        {
            var sensor = origin.AddComponent<MAuditorySensor>();
            sensor.ears = sensor.animalRoot = origin.transform;
            var source = sourceObject.AddComponent<MAuditoryEmitter>();
            source.radius = 10f;
            source.listenerScope = origin.transform;
            foreach (var direction in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right, Vector3.up, Vector3.down })
            {
                source.transform.position = direction * 2f;
                source.Emit(10f); sensor.Scan();
                Check(sensor.Heard == source, "Omnidirectional detection");
                float near = sensor.Loudness;
                source.transform.position = direction * 8f; sensor.Scan();
                Check(sensor.Loudness < near, "Distance attenuation");
            }
            source.transform.position = Vector3.forward * 11f; sensor.Scan();
            Check(!sensor.Heard, "Maximum radius");
            source.transform.position = Vector3.back * 2f; source.StopSound(); sensor.Scan();
            Check(!sensor.Heard, "Expired event");
            Debug.Log("AUDITORY_SENSOR_VERIFICATION_PASS: six directions, attenuation, maximum radius, expiry.");
        }
        finally
        {
            UnityEngine.Object.Destroy(origin);
            UnityEngine.Object.Destroy(sourceObject);
        }
    }
    /// <summary>Throws when a check fails.</summary>
    static void Check(bool condition, string label)
    { if (!condition) throw new InvalidOperationException(label); }
    /// <summary>Waits for Play mode and validates the policy contract.</summary>
    static void Poll()
    {
        if (!EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        if (++ticks < 300) return;
        try
        {
            VerifyAcoustics();
            ValidateLive();
            SessionState.SetBool("Manatee.AuditoryVerification", false);
            EditorApplication.Exit(0);
        }
        catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
    }
    /// <summary>Menu entry: opens scene 01 and starts the live check.</summary>
    [MenuItem("Manatee/Scene 01 training/Verify joint policy in Play mode")]
    public static void ValidateLive()
    {
            if (!EditorApplication.isPlaying) throw new InvalidOperationException("Enter Play without a trainer before verifying.");
            if (Unity.MLAgents.Academy.Instance.IsCommunicatorOn) throw new InvalidOperationException("Offline verification only; disconnect trainer.");
            var agents = UnityEngine.Object.FindObjectsByType<MAuditoryAttentionController>(FindObjectsSortMode.None);
            Check(agents.Length > 0, "No active auditory agents");
            foreach (var agent in agents)
            {
                var behavior = agent.swimmer.GetComponent<BehaviorParameters>();
                Check(behavior.BrainParameters.VectorObservationSize == 76 && behavior.BrainParameters.ActionSpec.NumContinuousActions == 8, "Auditory contract");
                Check(behavior.BehaviorType == BehaviorType.Default && behavior.BehaviorName == MAuditoryAttentionController.BehaviorName, "Single joint behavior");
                Check(agent.swimmer.GetComponentsInChildren<Unity.MLAgents.Agent>(true).Length == 1, "Only one Agent per animal");
                Check(!float.IsNaN(agent.gaze.Angles.x), "Finite gaze");
                var observations = new Unity.MLAgents.Sensors.VectorSensor(76);
                agent.swimmer.CollectObservations(observations);
                // Package API exposes this list only internally; inspect it before padding.
                var field = typeof(Unity.MLAgents.Sensors.VectorSensor).GetField("m_Observations",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var values = (System.Collections.Generic.List<float>)field.GetValue(observations);
                Check(values.Count == 76, "Actual observation count");
            }
            Debug.Log("JOINT_POLICY_VERIFICATION_PASS: scene initialization, actual 76 observations, 8 actions, single Agent, no trainer.");
    }
}
