using UnityEngine;

// Created only by the editor's visual attention test command, during Play.
/// <summary>Runs the Play mode visual attention course and displays detections, gaze and target completion by station.</summary>
public sealed class MAttentionTestCourse : MonoBehaviour
{
    static readonly string[] Stations = {
        "One nearby object", "Three distances", "Far object only",
        "Occluded object", "Out of range", "Empty section"
    };
    MObstacleAvoidanceAgent swimmer;
    MProximityAttentionAgent head;
    MAttentionScenarios stimuli;
    Camera view;
    Vector3 departure;
    int station, activePoints;
    bool finished, hidden;
    Quaternion bodyHeading;
    public bool Preview { get; private set; }

    public void Initialize(MObstacleAvoidanceAgent agent, bool preview)
    {
        swimmer = agent;
        head = agent.gaze.GetComponent<MProximityAttentionAgent>();
        stimuli = agent.gaze.GetComponent<MAttentionScenarios>();
        Preview = preview;
        head.DemoSelection = preview;
        stimuli.enabled = false;
        swimmer.ConfigureEvaluation(swimmer.trainingTarget);
        head.MaxStep = 0;
        var front = Vector3.ProjectOnPlane(agent.gaze.neutralFrame.forward, Vector3.up).normalized;
        bodyHeading = Quaternion.FromToRotation(front, Vector3.forward) * agent.Motor.Body.rotation;
        view = new GameObject("Visual attention course camera").AddComponent<Camera>();
        view.transform.SetParent(transform);
        view.depth = 100;
        view.fieldOfView = 58f;
        view.stereoTargetEye = StereoTargetEyeMask.None;
        Enter(0);
    }

    void Enter(int index)
    {
        station = (index + Stations.Length) % Stations.Length;
        finished = hidden = false;
        activePoints = 0;
        Bounds bounds = head.arena.bounds;
        departure = bounds.center + new Vector3(
            Mathf.Lerp(-.32f, .32f, station / (Stations.Length - 1f)) * bounds.size.x,
            0f, -.22f * bounds.size.z);
        var body = swimmer.Motor.Body;
        swimmer.Motor.ResetMotor();
        body.position = departure;
        body.rotation = bodyHeading;
        body.linearVelocity = body.angularVelocity = Vector3.zero;
        body.WakeUp();
        Physics.SyncTransforms();
        head.ClearFocus();
        var vision = swimmer.gaze.vision;
        Vector3 origin = vision.eyes.position;
        foreach (var point in stimuli.points) point.gameObject.SetActive(false);
        stimuli.screen.SetActive(false);
        float near = vision.Near * .75f;
        float middle = (vision.Near + vision.Middle) * .5f;
        float far = (vision.Middle + vision.range) * .5f;
        switch (station)
        {
            case 0: Place(0, origin, near, -10f); break;
            case 1:
                Place(0, origin, near, -10f);
                Place(1, origin, middle, 8f);
                Place(2, origin, far, -3f);
                break;
            case 2: Place(0, origin, far, 10f); break;
            case 3:
                Place(0, origin, middle, -10f);
                Place(1, origin, far, 12f);
                var ray = stimuli.points[0].Position - origin;
                stimuli.screen.transform.SetPositionAndRotation(origin + ray * .5f, Quaternion.LookRotation(ray));
                stimuli.screen.SetActive(true);
                break;
            case 4: Place(0, origin, vision.range + 3f, 6f); break;
        }
        swimmer.trainingTarget.position = departure + Vector3.forward * Mathf.Min(bounds.size.z * .5f, vision.range + 8f);
        swimmer.SetEvaluationRunning(true);
        Physics.SyncTransforms();
        Follow();
    }

    void Place(int index, Vector3 origin, float distance, float yaw)
    {
        activePoints = Mathf.Max(activePoints, index + 1);
        var point = stimuli.points[index];
        point.transform.position = origin + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * distance;
        point.priority = 5;
        point.available = true;
        point.gameObject.SetActive(true);
    }

    void LateUpdate()
    {
        if (!swimmer) return;
        Follow();
        if (!finished && swimmer.EvaluationContact)
        {
            finished = true;
            swimmer.SetEvaluationRunning(false);
        }
    }

    void Follow()
    {
        var eyes = swimmer.gaze.vision.eyes;
        view.transform.position = eyes.position + new Vector3(1.4f, 3.4f, -5f);
        view.transform.LookAt(eyes.position + Vector3.forward * 2f);
    }

    void OnGUI()
    {
        if (!swimmer) return;
        GUILayout.BeginArea(new Rect(12, 12, 340, 330), GUI.skin.box);
        GUILayout.Label($"Station {station + 1}/{Stations.Length} · {Stations[station]}");
        bool combined = swimmer.CombinedPolicy && !head.ControlsGaze;
        GUILayout.Label(combined ? "Learned gaze · ManateeLearnedAttention" : Preview ? "Rule-based preview" : "ONNX attention policy");
        var vision = swimmer.gaze.vision;
        if (combined) GUILayout.Label($"Head yaw {swimmer.gaze.Angles.x:F1}° · pitch {swimmer.gaze.Angles.y:F1}°");
        else GUILayout.Label("Focus: " + (head.Focus ? head.Focus.name : "none"));
        foreach (var p in stimuli.points)
        {
            if (!p.gameObject.activeSelf) continue;
            bool seen = false;
            foreach (var detected in vision.Detections) if (detected == p) seen = true;
            GUILayout.Label($"{p.name}   {Vector3.Distance(vision.eyes.position, p.Position):F1} m   {(seen ? "visible" : "undetected")}");
        }
        if (finished) GUILayout.Label("TrainingTarget reached");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Previous")) Enter(station - 1);
        if (GUILayout.Button("Repeat")) Enter(station);
        if (GUILayout.Button("Next")) Enter(station + 1);
        GUILayout.EndHorizontal();
        if (station == 3 && GUILayout.Button(stimuli.screen.activeSelf ? "Remove screen" : "Place screen"))
            stimuli.screen.SetActive(!stimuli.screen.activeSelf);
        if (station != 5 && GUILayout.Button(hidden ? "Show stimuli" : "Hide stimuli"))
        {
            hidden = !hidden;
            for (int i = 0; i < activePoints; i++) stimuli.points[i].gameObject.SetActive(!hidden);
        }
        GUILayout.EndArea();
    }
}
