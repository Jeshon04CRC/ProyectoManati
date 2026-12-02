using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Audits locomotion wiring and runs gait, target, reward and physics checks in disposable test scenes.
/// Writes the verification report to the project documentation.
/// </summary>
[InitializeOnLoad]
public static class MLocomotionVerification
{
    static readonly StringBuilder report = new StringBuilder();
    static int checks;
    static MLocomotionVerification()
    {
        EditorApplication.playModeStateChanged += OnPlayMode;
    }
    static void OnPlayMode(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool("ManateeVerification", false)) return;
        SessionState.SetBool("ManateeVerification", false);
        report.Clear();
        report.Append(SessionState.GetString("ManateeVerificationReport", ""));
        checks = SessionState.GetInt("ManateeVerificationChecks", 0);
        int exit = 0;
        try { PhysicsTests(); EpisodeRewardTests(); report.AppendLine("Completed checks: " + checks); }
        catch (Exception error) { report.AppendLine("FAIL: " + error); exit = 1; }
        Finish(exit);
        if (!Application.isBatchMode) EditorApplication.ExitPlaymode();
    }
    static void Finish(int exit)
    {
        File.WriteAllText(Path.Combine(Application.dataPath, "Manatee/Documentation/VerificationResults.txt"), report.ToString());
        Debug.Log(report.ToString());
        if (Application.isBatchMode) EditorApplication.Exit(exit);
    }
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
        report.AppendLine("PASS: " + message);
    }
    [MenuItem("Manatee/Verify locomotion")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Run verification from Edit mode.");
        report.Clear(); checks = 0;
        int exit = 0;
        try
        {
            Audit();
            MathTests();
            TargetTests();
            RetrainingTests();
            SessionState.SetString("ManateeVerificationReport", report.ToString());
            SessionState.SetInt("ManateeVerificationChecks", checks);
            SessionState.SetBool("ManateeVerification", true);
            EditorApplication.EnterPlaymode();
            return;

        }
        catch (Exception error) { report.AppendLine("FAIL: " + error); exit = 1; }
        Finish(exit);
    }
    static void Audit()
    {
        var scene = SceneManager.GetSceneByPath("Assets/Manatee/Scenes/01_LocomotionTraining.unity");
        bool opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene("Assets/Manatee/Scenes/01_LocomotionTraining.unity", OpenSceneMode.Additive);
        try
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var motor in root.GetComponentsInChildren<MSwimMotor>(true))
                {
                    motor.EnsureReady();
                    var body = motor.Body;
                    report.AppendLine($"BODY: {body.name}, mass={body.mass}, gravity={body.useGravity}, damping={body.linearDamping}, interpolation={body.interpolation}, constraints={body.constraints}");
                    Check(root.GetComponentsInChildren<Rigidbody>(true).Length == 1, "One physical Rigidbody in animal hierarchy");
                    var collider = body.GetComponent<CapsuleCollider>();
                    report.AppendLine($"CAPSULE: radius={collider.radius}, height={collider.height}, center={collider.center}, bounds={collider.bounds}");
                }
                var owners = new System.Collections.Generic.HashSet<Transform>();
                foreach (var tail in root.GetComponentsInChildren<MTailVisual>(true))
                    for (int i = 0; i < tail.bones.Length; i++) Record(owners, tail.bones[i], "tail", tail.axes[i]);
                foreach (var flipper in root.GetComponentsInChildren<MFlipperVisual>(true))
                {
                    Record(owners, flipper.leftCenter, "left center", flipper.leftCenterAxis);
                    Record(owners, flipper.leftTip, "left tip", flipper.leftTipAxis);
                    Record(owners, flipper.rightCenter, "right center", flipper.rightCenterAxis);
                    Record(owners, flipper.rightTip, "right tip", flipper.rightTipAxis);
                }
                foreach (var body in root.GetComponentsInChildren<MBodyVisual>(true))
                { Record(owners, body.bodyBone, "torso", body.bodyPitchAxis); Record(owners, body.visualPivot, "pivot", Vector3.right); }
                foreach (var gaze in root.GetComponentsInChildren<MGazeVisual>(true))
                { Record(owners, gaze.neck, "neck", gaze.neckPitchAxis); if (gaze.head) Record(owners, gaze.head, "head", gaze.headPitchAxis); }
                foreach (var animator in root.GetComponentsInChildren<Animator>(true))
                    Check(!animator.enabled || !animator.runtimeAnimatorController, "No active Animator controller writes procedural rig");
                foreach (var mesh in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    report.AppendLine($"MESH: {mesh.name}, bounds={mesh.bounds}");
            }
        }
        finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
    }
    static void Record(System.Collections.Generic.HashSet<Transform> owners, Transform bone, string role, Vector3 axis)
    {
        Check(bone && owners.Add(bone), "Unique assigned bone: " + role);
        report.AppendLine($"RIG {role}: {bone.name}, local={bone.localRotation}, world axis={bone.TransformDirection(axis)}, position={bone.position}");
    }
    static void MathTests()
    {
        for (int i = 0; i <= 1000; i++)
        {
            float phase = i / 1000f * 2f * Mathf.PI;
            float wave = MSwimMotor.SupportWave(phase);
            float reach = MFlipperVisual.ReachPush(phase);
            if (wave < 0f || wave > 1f || Mathf.Abs(reach) > 1.00001f) throw new Exception("Unbounded gait");
        }
        Check(Mathf.Abs(MFlipperVisual.ReachPush(2f * Mathf.PI - 0.0001f) - MFlipperVisual.ReachPush(0f)) < 0.001f, "Gait wrap continuity and bounded samples");
        Check(MSwimMotor.SupportWave(0f) == 0f && MSwimMotor.SupportWave(Mathf.PI) > 0f, "Alternating support timing");
    }
    static void TargetTests()
    {
        var randomState = UnityEngine.Random.state;
        var animal = new GameObject("TargetSamplerTest");
        animal.SetActive(false);
        var target = new GameObject("TestTarget");
        var volume = new GameObject("TestSpawnVolume");
        try
        {
            UnityEngine.Random.InitState(187);
            var box = volume.AddComponent<BoxCollider>();
            box.enabled = false;
            box.center = new Vector3(1f, -2f, 0.5f);
            box.size = new Vector3(6f, 2f, 4f);
            volume.transform.SetPositionAndRotation(new Vector3(20f, 3f, 15f), Quaternion.Euler(20f, 38f, 10f));
            volume.transform.localScale = new Vector3(2f, 0.5f, 3f);
            var agent = animal.AddComponent<MLocomotionAgent>();
            agent.metrics.logEpisodeSummary = agent.metrics.exportEpisodeCsv = false;
            agent.trainingTarget = target.transform;
            agent.targetSpawnBox = box;
            agent.useTrainingStages = true; // A box must win even when an old scene has stages enabled.
            agent.spawnObstacleLayers = 0;
            agent.requireClearSpawnPath = false;
            agent.successRadius = 0.05f;
            agent.spawnClearance = 0f;
            agent.movingTargetProbability = 1f;
            agent.movingTargetSpeed = 0.7f;
            agent.MaxStep = 137;
            animal.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>().BrainParameters.VectorObservationSize = 25;
            var configuredFields = System.Array.FindAll(typeof(MLocomotionAgent).GetFields(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public),
                field => field.DeclaringType == typeof(MLocomotionAgent) ||
                    field.DeclaringType == typeof(ManateeLocomotionAgentBase));
            var configuredValues = new object[configuredFields.Length];
            for (int i = 0; i < configuredFields.Length; i++) configuredValues[i] = configuredFields[i].GetValue(agent);
            agent.Initialize();
            Check(agent.MaxStep == 137 && agent.motor == null && agent.targetContactCollider == null,
                "Initialize preserves MaxStep and empty configured references");
            Check(agent.Motor.body == null && agent.Motor.bottomContact == null && agent.Motor.Body,
                "Motor resolves runtime components without serializing them");
            Vector3 sampleMin = Vector3.one * float.PositiveInfinity;
            Vector3 sampleMax = Vector3.one * float.NegativeInfinity;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < 4000; i++)
            {
                if (!agent.TrySampleTargetPosition(volume.transform.TransformPoint(box.center), out Vector3 sample) ||
                    !MLocomotionAgent.BoxContainsSphere(box, sample, 0.05f))
                    throw new Exception("Full-box sampling/containment failed");
                Vector3 local = volume.transform.InverseTransformPoint(sample) - box.center;
                sampleMin = Vector3.Min(sampleMin, local);
                sampleMax = Vector3.Max(sampleMax, local);
                sum += local;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                Check(sampleMin[axis] < -box.size[axis] * 0.35f && sampleMax[axis] > box.size[axis] * 0.35f,
                    "Full positive/negative coverage of box axis " + axis);
                Check(Mathf.Abs(sum[axis] / 4000f) < box.size[axis] * 0.03f, "Approximately centered uniform samples");
            }
            agent.maximumSpawnDistance = 0.001f;
            Check(!agent.TrySampleTargetPosition(Vector3.zero, out _), "Impossible distance filter returns failure without nearby fallback");
            agent.maximumSpawnDistance = 0f;
            Check(agent.useTrainingStages && agent.targetSpawnBox == box, "Sampling preserves configured references and stage flag");
            var move = typeof(MLocomotionAgent).GetMethod("MoveTarget",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var step = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), agent, move);
            for (int episode = 0; episode < 100; episode++)
            {
                agent.OnEpisodeBegin();
                if (!agent.IsMovingTarget || agent.TargetVelocity != Vector3.zero)
                    throw new Exception("Moving episode/reset state incorrect");
                for (int i = 0; i < 100; i++)
                {
                    Vector3 before = target.transform.position;
                    step(0.02f);
                    Vector3 local = volume.transform.InverseTransformPoint(target.transform.position) - box.center;
                    Vector3 half = box.size * 0.5f;
                    if (Mathf.Abs(local.x) > half.x + 0.0001f ||
                        Mathf.Abs(local.y) > half.y + 0.0001f || Mathf.Abs(local.z) > half.z + 0.0001f)
                        throw new Exception("Target escaped oriented/scaled spawn box");
                    if (Vector3.Distance(before, target.transform.position) > 0.0141f)
                        throw new Exception("Target exceeded configured world speed");
                }
            }
            Check(true, "100 target resets and 10,000 moving steps stay in rotated/scaled box at bounded speed");
            for (int i = 0; i < configuredFields.Length; i++)
                Check(object.Equals(configuredValues[i], configuredFields[i].GetValue(agent)),
                    "Reset/sampling preserves Inspector field " + configuredFields[i].Name);
            var obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                obstacle.layer = 31;
                obstacle.transform.position = volume.transform.TransformPoint(box.center);
                obstacle.transform.localScale = Vector3.one * 100f;
                agent.spawnObstacleLayers = 1 << 31;
                Check(!agent.TrySampleTargetPosition(Vector3.zero, out _), "Solid obstacle excludes all occupied spawn space");
            }
            finally { UnityEngine.Object.DestroyImmediate(obstacle); agent.spawnObstacleLayers = 0; }
            agent.spawnWaterVolume = box;
            Check(MLocomotionAgent.BoxContainsSphere(box, volume.transform.TransformPoint(box.center), 0.05f) &&
                !MLocomotionAgent.BoxContainsSphere(box, volume.transform.TransformPoint(box.center + box.size), 0.05f),
                "Water containment respects transformed volume");
            agent.spawnWaterVolume = null;
            agent.movingTargetProbability = 0f;
            agent.OnEpisodeBegin();
            Vector3 stationary = target.transform.position;
            step(1f);
            Check(!agent.IsMovingTarget && target.transform.position == stationary, "Zero probability keeps target stationary");
            agent.movingTargetProbability = 1f;
            agent.movingTargetSpeed = 0f;
            agent.OnEpisodeBegin();
            Check(!agent.IsMovingTarget, "Zero target speed uses stationary arrival rules");
            agent.targetSpawnBox = null;
            agent.OnEpisodeBegin();
            Check(!agent.IsMovingTarget, "Missing spawn box falls back to legacy static targets");
        }
        finally
        {
            UnityEngine.Random.state = randomState;
            UnityEngine.Object.DestroyImmediate(animal);
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(volume);
        }
    }

    static void RetrainingTests()
    {
        var animal = new GameObject("RetrainingTests");
        animal.SetActive(false);
        animal.transform.position = new Vector3(0f, 4.5f, 0f);
        var target = new GameObject("RetrainingTarget");
        var volume = new GameObject("RetrainingVolume");
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var randomState = UnityEngine.Random.state;
        try
        {
            UnityEngine.Random.InitState(187);
            floor.layer = 31;
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(100f, 1f, 100f);
            var sphere = target.AddComponent<SphereCollider>();
            sphere.radius = 0.15f;
            sphere.isTrigger = true;
            animal.AddComponent<CapsuleCollider>();
            var box = volume.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.enabled = false;
            box.size = new Vector3(20f, 9f, 20f);
            volume.transform.SetPositionAndRotation(new Vector3(0f, 5f, 0f), Quaternion.Euler(0, 37, 0));
            var agent = animal.AddComponent<MLocomotionAgent>();
            var behavior = animal.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
            behavior.BrainParameters.VectorObservationSize = 28;
            behavior.BrainParameters.ActionSpec = Unity.MLAgents.Actuators.ActionSpec.MakeContinuous(5);
            behavior.BehaviorType = Unity.MLAgents.Policies.BehaviorType.HeuristicOnly;
            agent.trainingTarget = target.transform;
            agent.targetSpawnBox = box;
            agent.observeTargetRelativeVelocity = true;
            agent.balancedHeightSampling = agent.balanceStaticMovingEpisodes = true;
            agent.movingTargetProbability = 0.5f;
            agent.randomizeMovingTargetSpeed = true;
            agent.spawnObstacleLayers = 1 << 31;
            agent.minimumSpawnDistance = 2f;
            agent.maximumSpawnDistance = 12f;
            agent.spawnSamplingAttempts = 2048;
            agent.metrics.logEpisodeSummary = agent.metrics.exportEpisodeCsv = false;
            animal.SetActive(true);
            agent.Initialize();
            var moveMethod = typeof(MLocomotionAgent).GetMethod("MoveTarget",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var move = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), agent, moveMethod);
            int[,] counts = new int[2, 3];
            int movingSteps = 0, verticalSteps = 0;
            for (int episode = 0; episode < 120; episode++)
            {
                agent.OnEpisodeBegin();
                int band = agent.CurrentHeightBand;
                if (band < 0 || agent.LastSpawnAttempts > agent.spawnSamplingAttempts)
                    throw new Exception("Balanced spawn failed: " + agent.SpawnStatus);
                counts[agent.IsMovingTarget ? 1 : 0, band]++;
                if (!MLocomotionAgent.BoxContainsSphere(box, target.transform.position, 0.2f) ||
                    target.transform.position.y <= 0.2f)
                    throw new Exception("Target outside box or floor clearance");
                if (!agent.IsMovingTarget) continue;
                for (int step = 0; step < 40; step++)
                {
                    Vector3 before = target.transform.position;
                    move(0.02f);
                    Vector3 delta = target.transform.position - before;
                    if (delta.magnitude > agent.EpisodeTargetSpeed * 0.02f + 0.0001f ||
                        Mathf.Abs(delta.y) > agent.maximumTargetVerticalSpeed * 0.02f + 0.0001f ||
                        agent.HeightBand(target.transform.position) != band)
                        throw new Exception("Pursuit target exceeded speed/band bounds");
                    if (delta.sqrMagnitude > 0.0000001f) movingSteps++;
                    if (Mathf.Abs(delta.y) > 0.00001f) verticalSteps++;
                }
            }
            for (int type = 0; type < 2; type++)
                for (int band = 0; band < 3; band++)
                    Check(counts[type, band] == 20, "Balanced 120 episodes: type " + type + ", band " + band);
            Check(movingSteps > 0 && verticalSteps > 0, "Mobile goals include real horizontal/vertical movement");
            // Verify the actual observation list, not the sensor's declared length.
            var observations = typeof(Unity.MLAgents.Sensors.VectorSensor).GetMethod("GetObservations",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            agent.observeTargetRelativeVelocity = false;
            var legacy = new Unity.MLAgents.Sensors.VectorSensor(25);
            agent.CollectObservations(legacy);
            var oldValues = (System.Collections.Generic.IReadOnlyList<float>)observations.Invoke(legacy, null);
            agent.observeTargetRelativeVelocity = true;
            var pursuit = new Unity.MLAgents.Sensors.VectorSensor(28);
            agent.CollectObservations(pursuit);
            var newValues = (System.Collections.Generic.IReadOnlyList<float>)observations.Invoke(pursuit, null);
            Check(oldValues.Count == 25 && newValues.Count == 28, "Legacy/pursuit observation lengths");
            for (int i = 0; i < 25; i++) Check(oldValues[i] == newValues[i], "Original observation unchanged: " + i);
            var weighted = new int[3];
            for (int i = 0; i < 600; i++)
                weighted[MLocomotionAgent.SelectHeightQuota(weighted, new Vector3(2, 1, 0), UnityEngine.Random.value)]++;
            Check(weighted[0] == 400 && weighted[1] == 200 && weighted[2] == 0, "Weighted quotas and disabled band");
            // Force an impossible lower band; it must report failure rather than use another height.
            agent.heightBandWeights = new Vector3(1, 0, 0);
            agent.spawnHeightRange = new Vector2(0f, 1f);
            agent.lowerBandTop = 0.01f;
            agent.spawnSamplingAttempts = 64;
            agent.OnEpisodeBegin();
            Check(agent.SpawnStatus.StartsWith("No valid target in band 0"), "Unreachable band fails explicitly");
        }
        finally
        {
            UnityEngine.Random.state = randomState;
            UnityEngine.Object.DestroyImmediate(animal);
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(volume);
            UnityEngine.Object.DestroyImmediate(floor);
        }
    }

    static void EpisodeRewardTests()
    {
        var animal = new GameObject("EpisodeRewardTest");
        animal.SetActive(false);
        var target = new GameObject("CaptureTargetTest");
        try
        {
            animal.AddComponent<CapsuleCollider>();
            var targetCollider = target.AddComponent<SphereCollider>();
            targetCollider.isTrigger = true;
            var agent = animal.AddComponent<MLocomotionAgent>();
            agent.trainingTarget = target.transform;
            agent.targetContactCollider = targetCollider;
            agent.metrics.logEpisodeSummary = agent.metrics.exportEpisodeCsv = false;
            agent.minDistance = agent.maxDistance = 3f;
            var parameters = animal.GetComponent<Unity.MLAgents.Policies.BehaviorParameters>();
            parameters.BrainParameters.ActionSpec = Unity.MLAgents.Actuators.ActionSpec.MakeContinuous(5);
            parameters.BrainParameters.VectorObservationSize = 25;
            parameters.BehaviorType = Unity.MLAgents.Policies.BehaviorType.HeuristicOnly;
            animal.SetActive(true);
            // This fixture drives the first physics tick directly, before the Academy can reset it.
            agent.OnEpisodeBegin();
            var tickMethod = typeof(MLocomotionAgent).GetMethod("FixedUpdate",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var tick = (Action)Delegate.CreateDelegate(typeof(Action), agent, tickMethod);
            target.transform.position = agent.Motor.Body.position;
            agent.Motor.Body.linearVelocity = Vector3.forward * 4f;
            Physics.SyncTransforms();
            tick();
            Check(agent.metrics.RecentEpisodes.Count == 1 &&
                agent.metrics.RecentEpisodes[0].result == MLocomotionMetrics.EpisodeResult.Captured,
                "Physical overlap captures immediately without stopping or holding");
            var capture = agent.metrics.RecentEpisodes[0];
            Check(Mathf.Abs(capture.terminalReward - agent.captureReward) < 0.0001f &&
                Mathf.Abs(capture.totalReward - capture.approachReward - capture.heightReward -
                    capture.headingReward - capture.pathReward - capture.timeReward - capture.terminalReward) < 0.0001f,
                "Capture bonus and reward section totals recorded before EndEpisode reset");
            tick();
            Check(agent.metrics.RecentEpisodes.Count == 1, "New episode does not duplicate previous capture");
            agent.episodeSeconds = 0f;
            tick();
            Check(agent.metrics.RecentEpisodes.Count == 2 &&
                agent.metrics.RecentEpisodes[1].result == MLocomotionMetrics.EpisodeResult.Timeout,
                "Timeout recorded separately from success");
            agent.enabled = false;
            Check(agent.metrics.RecentEpisodes.Count == 3 &&
                agent.metrics.RecentEpisodes[2].result == MLocomotionMetrics.EpisodeResult.Interrupted &&
                agent.metrics.FinishedEpisodeCount == 2 && Mathf.Approximately(agent.metrics.SuccessRate, 0.5f),
                "Interruption is logged and excluded from completed success rate");

            agent.infiniteSession = true;
            agent.episodeSeconds = 45f;
            agent.approachRewardPerMetre = agent.timePenaltyPerSecond = 0f;
            agent.enabled = true;
            agent.OnEpisodeBegin();
            int records = agent.metrics.RecentEpisodes.Count;
            int arrivals = 0;
            float beforeCapture = agent.GetCumulativeReward();
            float rewardBeforeArrival = beforeCapture;
            agent.TargetReached += (source, reached) => {
                arrivals++;
                float rewardAfterArrival = source.GetCumulativeReward();
                Check(Mathf.Abs(rewardAfterArrival - rewardBeforeArrival - source.captureReward) < 0.0001f,
                    "Arrival event follows capture reward");
                rewardBeforeArrival = rewardAfterArrival;
            };
            target.transform.position = agent.Motor.Body.position;
            Physics.SyncTransforms();
            tick();
            tick();
            Check(arrivals == 1 && agent.metrics.RecentEpisodes.Count == records &&
                Mathf.Abs(agent.GetCumulativeReward() - beforeCapture - agent.captureReward) < 0.0001f,
                "Infinite session continues and sustained contact rewards only once");
            target.transform.position += Vector3.forward * 4f;
            Physics.SyncTransforms();
            tick();
            target.transform.position = agent.Motor.Body.position;
            Physics.SyncTransforms();
            tick();
            Check(arrivals == 2, "Physical separation rearms capture");

            var respawnHost = new GameObject("TargetRespawnTest");
            respawnHost.SetActive(false);
            try
            {
                var respawn = respawnHost.AddComponent<TargetRespawnInFront>();
                respawn.target = target.transform;
                respawn.forwardDistance = 3f;
                respawn.heightOffset = 1f;
                respawnHost.SetActive(true);
                Check(respawn.referenceObject == animal.transform && respawn.allowedActivators.Length == 1 &&
                    respawn.allowedActivators[0] == animal.transform, "Respawner resolves the unique target owner");
                target.transform.position += Vector3.forward * 4f;
                Physics.SyncTransforms();
                tick();
                target.transform.position = agent.Motor.Body.position;
                Physics.SyncTransforms();
                tick();
                Vector3 expected = animal.transform.position + animal.transform.forward * 3f + Vector3.up;
                Check(Vector3.Distance(target.transform.position, expected) < 0.0001f && arrivals == 3,
                    "Respawner uses the reference forward and height after rewarded arrival");
                // Re-enable approach shaping to detect reward manufactured by teleportation.
                agent.approachRewardPerMetre = 0.5f;
                float afterRespawn = agent.GetCumulativeReward();
                tick();
                Check(Mathf.Abs(agent.GetCumulativeReward() - afterRespawn) < 0.0001f,
                    "Target teleport does not manufacture approach reward");
                agent.episodeSeconds = 0f;
                agent.infiniteSession = false;
                tick();
                agent.infiniteSession = true;
                agent.MaxStep = 1;
                tick();
                int infiniteRecords = agent.metrics.RecentEpisodes.Count;
                tick();
                Check(agent.MaxStep == 0 && agent.metrics.RecentEpisodes.Count == infiniteRecords,
                    "Infinite session ignores episode duration and MaxStep");
                agent.infiniteSession = false;
                tick();
                Check(agent.MaxStep == 1, "Disabling infinite session restores MaxStep");
                var timedOut = agent.metrics.RecentEpisodes[agent.metrics.RecentEpisodes.Count - 1];
                Check(timedOut.result == MLocomotionMetrics.EpisodeResult.Timeout &&
                    Mathf.Abs(timedOut.totalReward - timedOut.approachReward - timedOut.heightReward -
                        timedOut.headingReward - timedOut.pathReward - timedOut.timeReward -
                        timedOut.terminalReward) < 0.0001f,
                    "Normal session restores timeout and reward accounting");
            }
            finally { UnityEngine.Object.DestroyImmediate(respawnHost); }

        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(animal);
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    static void PhysicsTests()
    {
        var scene = SceneManager.CreateScene("LocomotionVerification", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var physics = scene.GetPhysicsScene();
        var animal = new GameObject("TestManatee");
        SceneManager.MoveGameObjectToScene(animal, scene);
        var body = animal.AddComponent<Rigidbody>();
        body.useGravity = false;
        var capsule = animal.AddComponent<CapsuleCollider>();
        capsule.direction = 2; capsule.radius = 0.82f; capsule.height = 3.17f;
        var contact = animal.AddComponent<MBottomContact>();
        contact.floorLayers = 1 << 3;
        var motor = animal.AddComponent<MSwimMotor>();
        motor.EnsureReady();
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        SceneManager.MoveGameObjectToScene(floor, scene);
        floor.layer = 3; floor.transform.position = new Vector3(0f, -0.5f, 0f);
        floor.transform.localScale = new Vector3(100f, 1f, 100f);
        Action<int> step = count => {
            for (int i = 0; i < count; i++)
            {
                Physics.SyncTransforms();
                contact.SendMessage("FixedUpdate"); motor.SendMessage("FixedUpdate"); physics.Simulate(Time.fixedDeltaTime);
                Vector3 v = body.linearVelocity;
                if (float.IsNaN(v.sqrMagnitude) || float.IsInfinity(v.sqrMagnitude) || v.magnitude > 10f)
                    throw new Exception("Non-finite or runaway velocity");
            }
        };
        try
        {
            body.position = new Vector3(0f, 4f, 0f);
            step(100); Check(body.linearVelocity.magnitude < 0.001f, "Rest has no hidden propulsion");
            float rise = 0f;
            foreach (float direction in new[] { 1f, -1f })
            {
                motor.ResetMotor(); body.position = new Vector3(0f, 10f, 0f);
                body.rotation = Quaternion.identity;
                body.linearVelocity = body.angularVelocity = Vector3.zero;
                motor.SetCommand(0f, 0f, 0f, direction);
                step(Mathf.CeilToInt(8f / Time.fixedDeltaTime));
                float travelled = (body.position.y - 10f) * direction;
                Check(travelled > 1.5f && travelled < 4f, "Controlled vertical travel in eight seconds, sign " + direction);
                if (direction > 0f) rise = travelled;
                else Check(Mathf.Abs(rise - travelled) < 0.1f, "Free-water ascent and descent are symmetric");
            }
            motor.ResetMotor(); body.position = new Vector3(0f, 4f, 0f);
            body.rotation = Quaternion.identity;
            body.linearVelocity = body.angularVelocity = Vector3.zero;
            motor.SetCommand(0.8f, 0.7f, 0f, 0f); step(300);
            Check(body.linearVelocity.z > 0.1f, "Swimming accelerates");
            float before = body.linearVelocity.magnitude;
            motor.Stop(); step(300); Check(body.linearVelocity.magnitude < before, "Stop decelerates through drag");
            motor.SetCommand(0f, 0f, 1f, 0f); step(200); Check(body.angularVelocity.y > 0f, "Right steering");
            motor.SetCommand(0f, 0f, -1f, 0f); step(200); Check(body.angularVelocity.y < 0f, "Left steering");
            motor.ResetMotor(); body.position = new Vector3(0f, 0.81f, 0f); body.rotation = Quaternion.identity;
            body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero;
            motor.SetCommand(0.6f, 0.5f, 0f, 0f); step(180);
            Check(contact.IsGrounded && motor.IsBottomWalking, "Flat landing activates bottom locomotion");
            Check(body.position.z > 0.05f && body.position.y > 0.75f, "Bottom advances without sinking");
            motor.Stop(); step(200); Check(body.linearVelocity.magnitude < 0.1f, "Grounded stop");
            motor.SetCommand(0f, 0f, 0f, 1f); step(300);
            Check(!motor.IsBottomWalking && body.position.y > 1f, "Upward command leaves support");
            motor.ResetMotor(); Check(!contact.IsGrounded && motor.WalkStrength == 0f && motor.Request == Vector4.zero, "Reset clears contacts and commands");
            motor.SetCommand(float.NaN, 0f, 0f, 0f); Check(motor.Request == Vector4.zero, "Non-finite command rejected");
            floor.transform.position = new Vector3(0f, 0f, 2f); floor.transform.localScale = new Vector3(100f, 100f, 1f);
            body.position = Vector3.zero; body.rotation = Quaternion.identity; body.linearVelocity = Vector3.zero;
            motor.SetCommand(0.8f, 0.6f, 0f, 0f); step(300);
            Check(!contact.IsGrounded && !motor.IsBottomWalking, "Wall never activates walking");
            Check(body.position.z < 0.5f, "Capsule cannot thrust through wall");
            UnityEngine.Object.DestroyImmediate(floor);
            for (int i = 0; i < 30; i++) { motor.SetCommand((i % 3) * 0.4f, 0.5f, i % 2 == 0 ? 1f : -1f, i % 2 == 0 ? 0.5f : -0.5f); step(100); }
            Check(true, "60 seconds of changing commands remain finite and bounded");
        }
        finally { UnityEngine.Object.DestroyImmediate(animal); if (floor) UnityEngine.Object.DestroyImmediate(floor); SceneManager.UnloadSceneAsync(scene); }
    }
}

