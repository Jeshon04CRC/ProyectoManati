using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// Auditory channel of the joint policy: appends 12 sound observations and shapes how the swimmer reacts to
/// simulated sounds.
/// </summary>
/// <remarks>
/// It produces no motor command of its own. The swimmer's eighth action (<c>attend</c>) sets
/// <see cref="HeadBlend"/>, which tells how much the head should follow the sound instead of visual interests.
/// During training it rewards turning the head towards relevant sounds before turning the body, and confirming
/// the source visually.
/// </remarks>
[DisallowMultipleComponent]
public sealed class MAuditoryAttentionController : MonoBehaviour
{
    /// <summary>Number of values appended to the observation vector.</summary>
    public const int ObservationCount = 12;
    /// <summary>Total continuous actions of the joint policy (5 locomotion + 2 head + 1 attention).</summary>
    public const int ActionCount = 8;
    /// <summary>ML-Agents behavior name of the joint locomotion, vision and hearing policy.</summary>
    public const string BehaviorName = "ManateeLocomotionAudioVisual";
    /// <summary>Agent that owns the policy and receives the auditory shaping reward.</summary>
    public MObstacleAvoidanceAgent swimmer;
    /// <summary>Gaze controller used to measure head alignment with the sound.</summary>
    public MHeadGazeController gaze;
    /// <summary>Sensor that selects the loudest audible sound.</summary>
    public MAuditorySensor hearing;
    /// <summary>Seconds after a sound starts during which it can attract attention.</summary>
    [Min(.1f)] public float attentionSeconds = 5f;
    /// <summary>Time the head is given to lead before body turns towards the sound are penalized.</summary>
    [Min(0f)] public float headLeadSeconds = .4f;
    /// <summary>Seconds needed for <see cref="HeadBlend"/> to go from 0 to 1.</summary>
    [Min(.05f)] public float responseSeconds = .3f;
    /// <summary>Multiplier applied to every auditory reward term.</summary>
    [Min(0f)] public float rewardScale = .25f;
    /// <summary>0 = head follows vision, 1 = head attends to the current sound.</summary>
    public float HeadBlend { get; private set; }
    /// <summary>True while a relevant sound (relevance &gt; 0.5) is still playing and recent enough to attend to.</summary>
    public bool Relevant => current && current.Remaining > 0f && eventAge < attentionSeconds && current.relevance > .5f;
    /// <summary>Weight of the visual attention reward; it shrinks while the head attends to a relevant sound.</summary>
    public float VisualRewardWeight => Relevant ? 1f - HeadBlend : 1f;
    MAuditoryEmitter current;
    int eventId;
    float eventAge, bestAlignment;
    bool confirmed;
    Vector3 previous;

    /// <summary>Clears the current sound and the head blend at the start of an episode.</summary>
    public void ResetAttention()
    {
        HeadBlend = eventAge = 0f;
        current = null; eventId = 0; previous = Vector3.zero; confirmed = false;
    }
    /// <summary>Re-scans the sensor and starts tracking a new sound event when it changes.</summary>
    void Refresh()
    {
        hearing.Scan();
        var sound = hearing.Heard;
        if (sound == current && (!sound || eventId == sound.EventId)) return;
        current = sound; eventId = sound ? sound.EventId : 0;
        eventAge = 0f; confirmed = false;
        bestAlignment = sound ? Alignment() : 0f;
    }
    /// <summary>Appends the 12 acoustic state values to the owning locomotion policy's observations.</summary>
    public void CollectObservations(VectorSensor sensor)
    {
        Refresh();
        Vector3 delta = current ? current.transform.position - hearing.ears.position : Vector3.zero;
        sensor.AddObservation(current ? 1f : 0f);
        sensor.AddObservation(swimmer.transform.InverseTransformDirection(delta.normalized));
        sensor.AddObservation(hearing.Loudness);
        sensor.AddObservation(current ? current.relevance : 0f);
        sensor.AddObservation(current ? Mathf.Clamp01(current.Remaining / Mathf.Max(.1f, attentionSeconds)) : 0f);
        sensor.AddObservation(current ? Mathf.Clamp01(delta.magnitude / Mathf.Max(.01f, current.radius)) : 0f);
        sensor.AddObservation(HeadBlend);
        sensor.AddObservation(Mathf.Clamp01(eventAge / Mathf.Max(.1f, attentionSeconds)));
        sensor.AddObservation(confirmed);
        sensor.AddObservation(IsVisible());
    }
    /// <summary>True when the visual source attached to the current sound is among the visible interests.</summary>
    bool IsVisible()
    {
        if (!current || !current.visualSource) return false;
        foreach (var point in gaze.vision.Detections) if (point == current.visualSource) return true;
        return false;
    }
    /// <summary>Evaluates the sound response in the locomotion decision and updates the head blend and reward.</summary>
    public void Apply(float attend, float yaw, float pitch, float bodySteering)
    {
        Refresh();
        float dt = Time.fixedDeltaTime;
        eventAge += dt;
        float desired = current && eventAge < attentionSeconds ? Mathf.Clamp01(Safe(attend)) : 0f;
        HeadBlend = Mathf.MoveTowards(HeadBlend, desired, dt / Mathf.Max(.05f, responseSeconds));
        Vector3 command = new Vector3(Safe(yaw), Safe(pitch), Safe(bodySteering));
        float reward = -dt * (.02f * command.sqrMagnitude + .04f * (command - previous).sqrMagnitude);
        if (Relevant)
        {
            float alignment = Alignment();
            if (alignment > bestAlignment)
            {
                reward += .3f * (alignment - bestAlignment) * HeadBlend;
                bestAlignment = alignment;
            }
            reward -= dt * .12f * (1f - alignment);
            gaze.vision.ScanVisible();
            if (!confirmed && IsVisible() && alignment > .97f && HeadBlend > .5f)
            { reward += .3f; confirmed = true; }
            float direction = MVisualAttentionSensor.Angles(Quaternion.Inverse(gaze.NeutralFrame) *
                (current.transform.position - hearing.ears.position)).x;
            float limit = direction < 0f ? gaze.left : gaze.right;
            bool headLed = eventAge >= headLeadSeconds &&
                Mathf.Sign(gaze.Angles.x) == Mathf.Sign(direction) && Mathf.Abs(gaze.Angles.x) >= .6f * limit;
            // Shape head-first inspection without blocking turns needed by navigation.
            if (Mathf.Abs(direction) > limit && !headLed && Mathf.Sign(command.z) == Mathf.Sign(direction))
                reward -= dt * .1f * Mathf.Abs(command.z) * HeadBlend;
        }
        else reward -= dt * .2f * HeadBlend;
        swimmer.AddReward(swimmer.AttentionTrainingRewardScale * rewardScale * reward);
        previous = command;
    }
    /// <summary>Cosine between the eye forward axis and the direction to the sound.</summary>
    float Alignment() => Vector3.Dot(gaze.vision.eyes.forward,
        (current.transform.position - hearing.ears.position).normalized);
    /// <summary>Replaces NaN/infinity with zero and clamps to [-1, 1].</summary>
    static float Safe(float x) => float.IsNaN(x) || float.IsInfinity(x) ? 0f : Mathf.Clamp(x, -1f, 1f);
}
