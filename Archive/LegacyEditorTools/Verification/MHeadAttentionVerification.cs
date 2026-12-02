using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEngine.SceneManagement;

/// <summary>
/// Checks visibility and gaze selection in the standalone fixture, then compares the frozen ONNX against known probe angles.
/// Known geometry supplies expected answers independently of the visibility implementation.
/// </summary>
[InitializeOnLoad]
public static class MHeadAttentionVerification
{
    const string Pending = "Manatee.HeadAttention.Verify";
    const string Menu = "Manatee/Legacy/Visual attention/Verify six scenarios";
    static MHeadAttentionVerification() => EditorApplication.playModeStateChanged += Changed;

    [MenuItem(Menu, true)]
    static bool CanRun() => !EditorApplication.isPlayingOrWillChangePlaymode && MHeadAttentionSetup.HasTrainingScene();

    [MenuItem(Menu)]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Start from Edit mode.");
        MHeadAttentionSetup.RequireTrainingScene();
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(MHeadAttentionSetup.ScenePath);
        SessionState.SetBool(Pending, true);
        EditorApplication.EnterPlaymode();
    }

    static void Changed(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
        SessionState.SetBool(Pending, false);
        // Let Academy start both policies and the physics clock before checking.
        double start = EditorApplication.timeSinceStartup;
        void WaitForPhysics()
        {
            if (Time.fixedTime < .4f && EditorApplication.timeSinceStartup - start < 30) return;
            EditorApplication.update -= WaitForPhysics;
            int status = 0;
            try { CheckScene(); }
            catch (Exception e) { Debug.LogException(e); status = 1; }
            if (Application.isBatchMode) EditorApplication.Exit(status);
            else EditorApplication.ExitPlaymode();
        }
        EditorApplication.update += WaitForPhysics;
    }

    static void Check(bool pass, string name)
    {
        if (!pass) throw new Exception("Attention verification failed: " + name);
        Debug.Log("Attention PASS " + name);
    }

    static void CheckScene()
    {
        var agent = UnityEngine.Object.FindFirstObjectByType<MHeadAttentionAgent>();
        var swimmer = agent.rig.motor.GetComponent<MLocomotionAgent>();
        var policy = swimmer.GetComponent<BehaviorParameters>();
        foreach (var animator in swimmer.GetComponentsInChildren<Animator>())
            Check(!animator.enabled || !animator.runtimeAnimatorController, "procedural rig has no competing Animator controller");
        Check(policy.Model && policy.BehaviorType == BehaviorType.InferenceOnly &&
            policy.BrainParameters.VectorObservationSize == 28 && policy.BrainParameters.ActionSpec.NumContinuousActions == 5 &&
            swimmer.StepCount > 0 && agent.StepCount > 0, "both agents stepped with original 28/5 model");
        var trials = agent.GetComponent<MAttentionScenarios>();
        trials.enabled = false;
        var points = trials.points;
        var a = points[0];
        var b = points[1];
        var c = points[2];
        var vision = agent.vision;
        var eyes = vision.eyes;
        var target = swimmer.trainingTarget;
        var root = swimmer.Motor.transform;
        Vector3 bodyPosition = root.position;
        Quaternion bodyRotation = root.rotation;
        Vector4 command = swimmer.Motor.Request;
        Vector3 origin = eyes.position;
        Quaternion frame = eyes.rotation;
        Vector3 At(float yaw, float pitch = 0f) => origin + frame * Quaternion.Euler(-pitch,yaw,0) * Vector3.forward * 5f;
        void Expect(MVisualInterest expected, string label)
        {
            Physics.SyncTransforms();
            vision.Scan();
            if (vision.Selected != expected)
            {
                var nearby = Physics.OverlapSphere(eyes.position, .005f, ~0, QueryTriggerInteraction.Collide);
                foreach (var hit in nearby) Debug.Log("Eye overlap: " + GetPath(hit.transform) +
                    " layer=" + hit.gameObject.layer + " trigger=" + hit.isTrigger + " self=" + hit.transform.IsChildOf(root));
            }
            Check(vision.Selected == expected, label);
        }
        a.transform.position = At(8); b.transform.position = At(-8); c.transform.position = At(0,-4);
        a.priority = 10; b.priority = 5; c.priority = 2;
        a.gameObject.SetActive(true);
        Expect(a,"1. single visible point");
        var self = new GameObject("Self occlusion fixture");
        self.transform.SetParent(root, false);
        self.transform.position = (origin + a.Position) * .5f;
        self.AddComponent<BoxCollider>().size = Vector3.one * .3f;
        try { Expect(a,"own body ignored even when ray starts outside its collider"); }
        finally { UnityEngine.Object.DestroyImmediate(self); }
        b.gameObject.SetActive(true); c.gameObject.SetActive(true);
        Expect(a,"2. highest visible priority");
        b.priority = a.priority;
        Expect(a,"equal priorities retain attention");
        b.priority = 5;
        a.visibilityCollider.enabled = false;
        Expect(b,"disabled collider releases focus");
        a.visibilityCollider.enabled = true;
        Expect(a,"restored collider is reacquired");
        a.gameObject.SetActive(false);
        Expect(b,"3. disappearance promotes B");
        trials.screen.transform.SetPositionAndRotation((origin+b.Position)*.5f, frame);
        trials.screen.SetActive(true);
        Expect(c,"4. occluded B promotes C");
        var embedded = GameObject.CreatePrimitive(PrimitiveType.Cube);
        embedded.transform.position = eyes.position;
        embedded.transform.localScale = Vector3.one * .2f;
        try { Expect(null,"ray origin inside a solid wall"); }
        finally { UnityEngine.Object.DestroyImmediate(embedded); }
        c.available = false;
        Expect(null,"occlusion and inactive status leave no target");
        trials.screen.SetActive(false);
        b.transform.position = At(100);
        Expect(null,"horizontal FOV");
        b.transform.position = At(0,65);
        Expect(null,"vertical FOV");
        a.transform.position = At(22,13); a.gameObject.SetActive(true);
        Expect(a,"5. visible but anatomically unreachable");
        var sensor = new Unity.MLAgents.Sensors.VectorSensor(MHeadAttentionAgent.ObservationCount);
        agent.CollectObservations(sensor);
        Check(Mathf.Abs(agent.Goal.x-agent.right)<.02f && Mathf.Abs(agent.Goal.y-agent.up)<.02f, "reachable yaw/pitch goal");
        var action = new ActionBuffers(new float[]{1f,1f}, Array.Empty<int>());
        for (int i = 0; i < 200; i++) agent.OnActionReceived(action);
        Check(agent.Angles.x == agent.right && agent.Angles.y == agent.up && agent.LimitViolations == 0,
            "positive stops under repeated extreme actions");
        Check(agent.ReachableError < .2f, "measured FBX eye direction matches command at positive stops");
        action.ContinuousActions.Array[0] = action.ContinuousActions.Array[1] = -1f;
        for (int i = 0; i < 250; i++) agent.OnActionReceived(action);
        Check(agent.Angles.x == -agent.left && agent.Angles.y == -agent.down, "negative stops");
        a.gameObject.SetActive(false);
        b.transform.position = At(0); c.available = true;
        Expect(b,"6. combined scene reacquires B");
        b.gameObject.SetActive(false);
        Expect(c,"combined scene switches to C");
        c.gameObject.SetActive(false);
        Expect(null,"combined scene loses all points");
        agent.CollectObservations(sensor);
        Check(agent.Goal == Vector2.zero, "rest is the RL goal without points");
        Check(target == swimmer.trainingTarget && bodyPosition == root.position && bodyRotation == root.rotation &&
            command == swimmer.Motor.Request, "head actions preserve body, command and destination");
        if (agent.GetComponent<BehaviorParameters>().Model)
        {
            EvaluatePolicy(agent, trials);
            CompareSwimming(agent, swimmer, trials);
        }
        Debug.Log("Attention verification complete. Neck = " + agent.rig.neck.name);
    }

    static string GetPath(Transform node) => node.parent ? GetPath(node.parent) + "/" + node.name : node.name;

    static void EvaluatePolicy(MHeadAttentionAgent agent, MAttentionScenarios trials)
    {
        // Held-out angle sequence. Advance both policies on the same Academy
        // clock, holding body pose fixed to isolate the head response.
        agent.MaxStep = 0;
        agent.EndEpisode();
        var probes = new[] { new Vector2(9,4), new Vector2(-8,3), Vector2.zero,
            new Vector2(5,-5), new Vector2(-11,-4), new Vector2(26,12), Vector2.zero };
        var point = trials.points[0];
        float total = 0, restingBaseline = 0, rest = 0;
        int samples = 0, restSamples = 0, fixedSamples = 0;
        foreach (var probe in probes)
        {
            point.available = true;
            point.gameObject.SetActive(probe != Vector2.zero);
            for (int i = 0; i < 150; i++)
            {
                point.transform.position = agent.vision.eyes.position +
                    agent.NeutralFrame * Quaternion.Euler(-probe.y,probe.x,0) * Vector3.forward * 5f;
                Physics.SyncTransforms();
                Academy.Instance.EnvironmentStep();
                if (i < 50) continue; // allow one second after every switch
                if (probe == Vector2.zero) { rest += agent.ReachableError; restSamples++; continue; }
                if (agent.vision.Selected != point)
                    throw new Exception("Held-out visible target missing during ONNX evaluation.");
                total += agent.ReachableError;
                restingBaseline += Vector3.Angle(Vector3.forward, Quaternion.Euler(-agent.Goal.y,agent.Goal.x,0) * Vector3.forward);
                samples++;
                if (agent.ReachableError <= agent.fixationDegrees) fixedSamples++;
            }
        }
        Debug.Log($"Attention held-out ONNX: mean reachable error {total/samples:F2} deg; neutral baseline {restingBaseline/samples:F2} deg; " +
            $"within {agent.fixationDegrees:F1} deg {100f*fixedSamples/samples:F1}%; rest error {rest/restSamples:F2} deg.");
        Check(total < restingBaseline, "learned policy improves on resting head for held-out directions");
    }

    static void CompareSwimming(MHeadAttentionAgent head, MLocomotionAgent swimmer, MAttentionScenarios trials)
    {
        var rb = swimmer.Motor.Body;
        var start = rb.position;
        var rotation = rb.rotation;
        var physics = swimmer.gameObject.scene.GetPhysicsScene();
        var offsets = new[] { new Vector3(0,0,4), new Vector3(1,0,5), new Vector3(-1,.5f,5),
            new Vector3(1,-.4f,6), new Vector3(-2,0,6), new Vector3(.5f,.4f,4) };
        var initialMode = Physics.simulationMode;
        var initialRandom = UnityEngine.Random.state;
        var initialInterpolation = rb.interpolation;
        int[] captures = new int[2];
        float[] seconds = new float[2];
        int[] activeTimes = new int[offsets.Length];
        int matched = 0;
        swimmer.ConfigureEvaluation(swimmer.trainingTarget);
        var shape = rb.GetComponent<Collider>();
        var targetShape = swimmer.trainingTarget.GetComponent<Collider>();
        try
        {
            Physics.simulationMode = SimulationMode.Script;
            rb.interpolation = RigidbodyInterpolation.None;
            trials.stage = 6;
            trials.seed = 313;
            trials.enabled = true;
            head.EndEpisode();
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    trials.enabled = false;
                    head.gameObject.SetActive(false);
                }
                for (int i = 0; i < offsets.Length; i++)
                {
                    // Align both policies to a decision boundary before each launch.
                    while (Academy.Instance.StepCount % 5 != 0) Academy.Instance.EnvironmentStep();
                    UnityEngine.Random.InitState(313 + i);
                    swimmer.SetEvaluationRunning(false);
                    rb.position = start; rb.rotation = rotation;
                    rb.linearVelocity = rb.angularVelocity = Vector3.zero;
                    swimmer.Motor.ResetMotor();
                    swimmer.trainingTarget.position = start + rotation * offsets[i];
                    Physics.SyncTransforms();
                    swimmer.SetEvaluationRunning(true);
                    int arrival = -1;
                    for (int tick = 1; tick <= 1500; tick++)
                    {
                        Academy.Instance.EnvironmentStep();
                        // All FixedUpdate components on PhysicsRoot (motor/contact).
                        rb.gameObject.SendMessage("FixedUpdate", SendMessageOptions.DontRequireReceiver);
                        if (pass == 0) trials.SendMessage("FixedUpdate");
                        physics.Simulate(Time.fixedDeltaTime);
                        if (swimmer.EvaluationContact || Physics.ComputePenetration(shape,shape.transform.position,
                            shape.transform.rotation,targetShape,targetShape.transform.position,targetShape.transform.rotation,
                            out _,out _))
                        {
                            arrival = tick;
                            captures[pass]++;
                            seconds[pass] += tick * Time.fixedDeltaTime;
                            break;
                        }
                    }
                    if (pass == 0) activeTimes[i] = arrival;
                    else if (arrival == activeTimes[i]) matched++;
                }
            }
        }
        finally
        {
            rb.interpolation = initialInterpolation;
            Physics.simulationMode = initialMode;
            UnityEngine.Random.state = initialRandom;
        }
        Debug.Log($"Attention paired swim: enabled {captures[0]}/{offsets.Length}, mean capture {seconds[0]/Mathf.Max(1,captures[0]):F2}s; " +
            $"disabled {captures[1]}/{offsets.Length}, mean capture {seconds[1]/Mathf.Max(1,captures[1]):F2}s; identical arrival ticks/outcomes {matched}/{offsets.Length}.");
        Check(captures[0] > 0 && captures[0] == captures[1], "paired swimming capture counts");
    }

}
