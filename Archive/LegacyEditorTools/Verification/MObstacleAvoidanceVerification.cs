using System;
using System.Reflection;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Replays the same trajectory and actions on both agent types to check their shared locomotion rewards.
/// </summary>
public static class MObstacleAvoidanceVerification
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static FieldInfo Field(Agent agent, string name) =>
        agent.GetType().GetField(name, Fields) ?? typeof(ManateeLocomotionAgentBase).GetField(name, Fields);

    static void Set(Agent agent, string name, object value) =>
        Field(agent, name).SetValue(agent, value);

    static float Read(Agent agent, string name) =>
        (float)Field(agent, name).GetValue(agent);

    static Agent Create(Type type, Scene scene, Transform target)
    {
        var animal = new GameObject(type.Name + "ParityTest");
        SceneManager.MoveGameObjectToScene(animal, scene);
        var motor = animal.AddComponent<MSwimMotor>();
        motor.EnsureReady();
        var agent = (ManateeLocomotionAgentBase)animal.AddComponent(type);
        var metrics = animal.GetComponent<MLocomotionMetrics>();
        metrics.logEpisodeSummary = metrics.exportEpisodeCsv = false;
        Set(agent, "motor", motor);
        Set(agent, "body", motor.Body);
        Set(agent, "trainingTarget", target);
        Set(agent, "ready", true);
        Set(agent, "episodeActive", true);
        Set(agent, "episodeSeconds", 1000f);
        Set(agent, "failureDistance", 1000f);
        Set(agent, "enableApproachShaping", true);
        Set(agent, "enableStraightPathReward", true);
        Set(agent, "enableEfficiencyShaping", true);
        // This fixture skips the normal episode reset to replay the same positions on both agents.
        Set(agent, "episodeActionCost", agent.actionChangePenalty);
        Set(agent, "episodeTravelCost", agent.excessTravelPenaltyPerMetre);
        Set(agent, "episodeTimeCost", agent.timePenaltyPerSecond);
        Set(agent, "episodeMovingTimeMultiplier", agent.movingTimePenaltyMultiplier);
        Set(agent, "heightProgressRewardPerMetre", 0.08f);
        Set(agent, "headingProgressReward", 0.03f);
        Set(agent, "heightDelayPenalty", 0.01f);
        Set(agent, "headingDelayPenalty", 0.005f);
        Set(agent, "previousForward", Vector3.forward);
        Set(agent, "previousTargetPosition", target.position);
        Set(agent, "previousDistance", target.position.magnitude);
        Set(agent, "closestDistance", target.position.magnitude);
        return agent;
    }

    static void Tick(Agent agent, Vector3 position, Quaternion rotation, float[] actions)
    {
        var body = agent.GetComponent<Rigidbody>();
        body.position = position;
        body.rotation = rotation;
        agent.OnActionReceived(new ActionBuffers(new ActionSegment<float>(actions), ActionSegment<int>.Empty));
        agent.GetType().GetMethod("FixedUpdate", Fields).Invoke(agent, null);
    }

    [MenuItem("Manatee/Verify obstacle reward parity")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Run reward parity in Edit mode.");
        Scene scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var target = new GameObject("ParityTarget");
            SceneManager.MoveGameObjectToScene(target, scene);
            target.transform.position = new Vector3(4, 3, 10);
            var original = Create(typeof(MLocomotionAgent), scene, target.transform);
            var obstacle = Create(typeof(MObstacleAvoidanceAgent), scene, target.transform);
            var sections = new[] { "approachTotal", "heightTotal", "headingTotal", "pathTotal", "efficiencyTotal", "timeTotal" };
            const float tolerance = 0.000001f;
            var previous = new float[sections.Length];
            var exercised = new bool[sections.Length];
            var setMoving = typeof(ManateeLocomotionAgentBase)
                .GetProperty(nameof(ManateeLocomotionAgentBase.IsMovingTarget)).GetSetMethod(true);
            for (int step = 0; step < 12; step++)
            {
                bool moving = step >= 6;
                foreach (var agent in new[] { original, obstacle })
                    setMoving.Invoke(agent, new object[] { moving });
                Vector3 position = new Vector3(step * 0.1f, step * 0.05f, step % 3 == 0 ? 0.2f : 0.8f);
                Quaternion rotation = Quaternion.Euler(0, step % 2 == 0 ? 30 : -10, 0);
                float[] actions = { 0.8f, -0.2f, step % 2 == 0 ? 0.5f : -0.5f, 0.3f, -1f };
                Tick(original, position, rotation, actions);
                Tick(obstacle, position, rotation, actions);
                for (int i = 0; i < sections.Length; i++)
                {
                    string section = sections[i];
                    float current = Read(original, section);
                    exercised[i] |= Mathf.Abs(current - previous[i]) > tolerance;
                    previous[i] = current;
                    if (Mathf.Abs(current - Read(obstacle, section)) > tolerance)
                        throw new Exception($"Reward mismatch at step {step} in {section}.");
                }
                if (Mathf.Abs(original.GetCumulativeReward() - obstacle.GetCumulativeReward()) > tolerance)
                    throw new Exception($"Total reward mismatch at step {step}.");
                if (moving) target.transform.position += new Vector3(0.2f, -0.1f, 0.1f);
            }
            for (int i = 0; i < sections.Length; i++)
                if (!exercised[i])
                    throw new Exception("Test did not exercise " + sections[i]);
            Debug.Log("PASS obstacle reward parity: 12 static/moving trajectory steps, retreat, action changes, all six reward sections and cumulative rewards match.");
        }
        finally
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var agent in root.GetComponentsInChildren<Agent>())
                    Set(agent, "episodeActive", false);
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }
}
