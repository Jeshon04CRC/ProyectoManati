using System;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using UnityEngine;

/// <summary>
/// Scene 01 bootstrap for the joint <c>ManateeLocomotionAudioVisual</c> policy. Runs before any agent
/// initializes and turns every <see cref="MObstacleAvoidanceAgent"/> in the scene into a locomotion + vision +
/// hearing agent.
/// </summary>
/// <remarks>
/// <para>For each agent it adds an <see cref="MAuditorySensor"/> and an <see cref="MAuditoryAttentionController"/>,
/// sets the behavior name, observation size (76) and action count (8), and creates a simulated sound source.</para>
/// <para>During Play it cycles each source through six directions around the animal (front, back, left, right,
/// above, below); 30 % of the sounds are irrelevant so the policy learns to ignore them.</para>
/// </remarks>
[DefaultExecutionOrder(-10000)]
public sealed class MAuditoryTrainingSetup : MonoBehaviour
{
    /// <summary>Optional ONNX assigned to the agents (used when no trainer is connected).</summary>
    public Unity.InferenceEngine.ModelAsset jointModel;
    /// <summary>Sound duration, silence between sounds and audible radius (metres).</summary>
    public float soundSeconds = 5f, silenceSeconds = 3f, detectionRadius = 15f;
    /// <summary>Random distance range (metres) of each sound from the eyes.</summary>
    public Vector2 distanceRange = new Vector2(2f, 6f);
    /// <summary>Maximum height offset (metres) of a sound above or below the eyes.</summary>
    public float heightRange = 2f;
    /// <summary>Multiplier for the auditory shaping reward.</summary>
    [Min(0f)] public float auditoryRewardScale = .25f;
    /// <summary>Enables rest and fixed point-of-interest episodes on the agents.</summary>
    [SerializeField] bool trainRestAndFixedInterest = true;
    /// <summary>Forces one activity when testing in Play mode without the Python trainer.</summary>
    [Tooltip("Select a task for Play mode testing without the Python trainer.")]
    [SerializeField] ManateeLocomotionAgentBase.ActivityPreview previewTask;
    /// <summary>Random seed for the sound schedule.</summary>
    public int seed = 187;
    /// <summary>Sound schedule of one agent.</summary>
    sealed class Station
    {
        public MObstacleAvoidanceAgent swimmer;
        public MAuditoryEmitter source;
        public float next;
        public int scenario;
    }
    Station[] stations;
    System.Random random;
    /// <summary>Configures every agent and creates its sound source (scene 01 only).</summary>
    void Awake()
    {
        if (gameObject.scene.path != "Assets/Manatee/Scenes/01_LocomotionTraining.unity")
            throw new InvalidOperationException("Auditory training setup belongs only in scene 01.");

        random = new System.Random(seed);
        var swimmers = new System.Collections.Generic.List<MObstacleAvoidanceAgent>();
        foreach (var root in gameObject.scene.GetRootGameObjects())
            swimmers.AddRange(root.GetComponentsInChildren<MObstacleAvoidanceAgent>(true));
        var preview = previewTask != ManateeLocomotionAgentBase.ActivityPreview.Mixed &&
            !Academy.Instance.IsCommunicatorOn ? previewTask : ManateeLocomotionAgentBase.ActivityPreview.Mixed;
        stations = new Station[swimmers.Count];
        for (int i = 0; i < swimmers.Count; i++)
        {
            var swim = swimmers[i];
            swim.AdditionalTrainingEnabled = trainRestAndFixedInterest;
            swim.PreviewTask = preview;
            if (!swim.gaze || !swim.observeTargetRelativeVelocity)
                throw new InvalidOperationException("Auditory training requires gaze and the 28/5 swim contract.");
            swim.jointAuditoryPolicy = true;
            var hearing = swim.gameObject.AddComponent<MAuditorySensor>();
            hearing.ears = swim.gaze.vision.eyes;
            hearing.animalRoot = swim.transform;
            var attention = swim.gameObject.AddComponent<MAuditoryAttentionController>();
            attention.swimmer = swim; attention.gaze = swim.gaze; attention.hearing = hearing;
            attention.attentionSeconds = soundSeconds; attention.rewardScale = auditoryRewardScale;
            swim.auditory = attention; swim.gaze.auditory = attention;
            var behavior = swim.GetComponent<BehaviorParameters>();
            if (jointModel) behavior.Model = jointModel;
            behavior.BehaviorName = MAuditoryAttentionController.BehaviorName;
            behavior.BehaviorType = BehaviorType.Default;
            behavior.BrainParameters.VectorObservationSize = swim.ObservationCount;
            behavior.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(MAuditoryAttentionController.ActionCount);
            // One decision stream drives the entire animal, including all repeated physics steps.
            swim.GetComponent<DecisionRequester>().TakeActionsBetweenDecisions = true;
            var sourceObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sourceObject.name = "Simulated sound source " + i;
            sourceObject.transform.SetParent(transform, false);
            sourceObject.transform.localScale = Vector3.one * .3f;
            sourceObject.layer = 2;
            var collider = sourceObject.GetComponent<Collider>(); collider.isTrigger = true;
            var visual = sourceObject.AddComponent<MVisualInterest>();
            visual.visibilityCollider = collider; visual.priority = -10;
            var emitter = sourceObject.AddComponent<MAuditoryEmitter>();
            emitter.visualSource = visual; emitter.listenerScope = swim.transform;
            emitter.radius = detectionRadius;
            sourceObject.SetActive(false);
            stations[i] = new Station { swimmer = swim, source = emitter, next = silenceSeconds, scenario = i };
        }
    }

    /// <summary>Enables agents that need activity training once the trainer is connected.</summary>
    void Start()
    {
        foreach (var station in stations)
        {
            var swimmer = station.swimmer;
            if (swimmer.enabled || !swimmer.gameObject.activeInHierarchy) continue;
            if (swimmer.PreviewTask != ManateeLocomotionAgentBase.ActivityPreview.Mixed ||
                ((swimmer.HasBreathTrainingSurface || swimmer.AdditionalTrainingEnabled) &&
                Academy.Instance.IsCommunicatorOn))
                swimmer.enabled = true;
        }
    }

    /// <summary>Alternates sound and silence for every agent.</summary>
    void FixedUpdate()
    {
        foreach (var station in stations)
        {
            if (!station.swimmer.isActiveAndEnabled)
            { station.source.gameObject.SetActive(false); continue; }
            if (Time.fixedTime < station.next) continue;
            if (station.source.gameObject.activeSelf)
            {
                station.source.StopSound(); station.source.gameObject.SetActive(false);
                station.next = Time.fixedTime + silenceSeconds; continue;
            }
            // Direction coverage is independent of relevance to prevent memorizing sides.
            int scenario = station.scenario++ % 6;
            float yaw = new[] { 0f, 180f, -90f, 90f, 45f, -135f }[scenario];
            float distance = Mathf.Lerp(distanceRange.x, distanceRange.y, (float)random.NextDouble());
            float height = scenario == 4 ? heightRange : scenario == 5 ? -heightRange :
                Mathf.Lerp(-heightRange, heightRange, (float)random.NextDouble());
            var swim = station.swimmer;
            station.source.transform.position = swim.gaze.vision.eyes.position + swim.transform.rotation *
                (Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * distance + Vector3.up * height);
            station.source.relevance = random.NextDouble() < .3 ? 0f : 1f;
            station.source.intensity = Mathf.Lerp(.6f, 1f, (float)random.NextDouble());
            station.source.gameObject.SetActive(true);
            station.source.Emit(soundSeconds);
            station.next = Time.fixedTime + soundSeconds;
        }
    }
}
