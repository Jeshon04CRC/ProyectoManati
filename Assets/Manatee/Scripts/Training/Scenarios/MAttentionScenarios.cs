using System;
using Unity.MLAgents;
using UnityEngine;

/// <summary>
/// Visual-attention curriculum used in scene 01: spawns up to three stimuli (<see cref="MVisualInterest"/>)
/// with different priorities, distances and occlusion around the swimming manatee.
/// </summary>
/// <remarks>
/// Stimuli are free-standing trigger colliders, never part of the body. Their positions are sampled in a frame
/// that moves with the animal (or in world space with <see cref="worldAnchored"/>), one section at a time.
/// </remarks>
[DisallowMultipleComponent]
public sealed class MAttentionScenarios : MonoBehaviour
{
    /// <summary>Curriculum stage: higher stages add mixed distances, occlusion, outside-FOV and passing layouts.</summary>
    [Range(1, 6)] public int stage = 1;
    /// <summary>Optional box that limits where stimuli can be placed.</summary>
    public BoxCollider sectionBounds;
    /// <summary>Gives each stimulus its own onset time and duration within a section.</summary>
    [Tooltip("Give each stimulus its own appearance time and duration within the section.")]
    public bool staggeredPresentation;
    /// <summary>Random range (seconds) between consecutive stimulus onsets.</summary>
    public Vector2 onsetSpacing = new Vector2(.6f, 2.2f);
    /// <summary>Random range (seconds) a stimulus stays visible.</summary>
    public Vector2 visibleSeconds = new Vector2(1.5f, 6f);
    /// <summary>Random range (seconds) without stimuli between sections.</summary>
    public Vector2 quietSeconds = new Vector2(.6f, 2f);
    readonly int[] order = { 0, 1, 2 };
    readonly float[] starts = new float[3], ends = new float[3];
    float sectionSeconds;
    int important;
    /// <summary>Width in degrees of the band just outside the field of view used by the "Outside" layout.</summary>
    [Min(.1f)] public float outsideBandWidth = 5f;
    /// <summary>Spatial arrangement of the stimuli in a section.</summary>
    enum Layout { Near, Middle, Mixed, Far, Occluded, Outside, Passing, Single, Empty }
    Layout layout;
    /// <summary>Random seed for reproducible stimulus sequences.</summary>
    public int seed = 187;
    /// <summary>Duration of a non-staggered section in seconds.</summary>
    [Min(1f)] public float trialSeconds = 4f;
    /// <summary>The three stimuli (A, B, C) that are moved around.</summary>
    public MVisualInterest[] points;
    /// <summary>Occluder placed between the animal and a stimulus in "Occluded" layouts.</summary>
    public GameObject screen;
    /// <summary>Eye sensor used as the origin of the sampling frame.</summary>
    public MVisualAttentionSensor vision;
    /// <summary>Neutral eye frame used to orient the sampling frame.</summary>
    public Transform neutralFrame;
    /// <summary>Places each presentation in world space so the animal swims past it.</summary>
    [Tooltip("Place each presentation in world space so the animal swims past it.")]
    public bool worldAnchored;
    /// <summary>Priority assigned to stimulus <paramref name="index"/> (A = 10, B = 5, C = 2).</summary>
    public static int StagePriority(int index) => index == 0 ? 10 : index == 1 ? 5 : 2;
    System.Random random;
    int episode, activeStage;
    float clock;
    bool firstSection;
    readonly Vector3[] offsets = new Vector3[3];
    readonly bool[] present = new bool[3];
    bool coverA, running, placeInWorld;

    /// <summary>Resets the random sequence and starts the first section of an episode.</summary>
    public void BeginEpisode()
    {
        activeStage = Mathf.Clamp(Mathf.RoundToInt(Academy.Instance.EnvironmentParameters
            .GetWithDefault("attention_stage", stage)), 1, 6);
        random = new System.Random(unchecked(seed + episode++ * 7919));
        clock = 0f;
        running = true;
        firstSection = true;
        Sample();
    }

    /// <summary>Uniform random value in [minimum, maximum).</summary>
    float Between(float minimum, float maximum) =>
        minimum + (float)random.NextDouble() * (maximum - minimum);

    /// <summary>Chooses the layout and the stimulus offsets of the next section.</summary>
    void Sample()
    {
        placeInWorld = true;
        sectionSeconds = trialSeconds;
        if (sectionBounds)
        {
            layout = (Layout)random.Next(9);
            if (staggeredPresentation)
            {
                // Start each episode with a presentation of all three, then vary the layout.
                if (firstSection) layout = Layout.Mixed;
                firstSection = false;
                ScheduleSection();
            }
            return;
        }
        float sign = random.Next(2) == 0 ? -1f : 1f;
        for (int i = 0; i < 3; i++)
        {
            float yaw = i == 0 ? sign * Between(3f, 10f) : i == 1 ? -sign * Between(4f, 11f) : 0f;
            float pitch = i == 2 ? -5f : Between(-4f, 4f);
            if (activeStage >= 5 && (activeStage == 5 || random.Next(3) == 0))
            {
                yaw *= 3f;
                pitch = Between(-20f, 20f);
            }
            offsets[i] = Quaternion.Euler(-pitch, yaw, 0) * Vector3.forward * Between(4.5f, 7f);
            present[i] = activeStage == 6 ? random.Next(4) != 0 : i == 0 || (activeStage >= 2 && i == 1);
            points[i].priority = activeStage == 6 ? random.Next(1, 11) : StagePriority(i);
        }
        coverA = activeStage == 4 || (activeStage == 6 && random.Next(2) == 0);
    }

    /// <summary>Number of stimuli shown by the current layout.</summary>
    int SectionCount => layout == Layout.Empty ? 0 :
        layout == Layout.Single || layout == Layout.Passing ? 1 : points.Length;

    /// <summary>Random value inside a (min, max) range with a 0.1 s floor.</summary>
    float SampleRange(Vector2 range) => Between(Mathf.Max(.1f, range.x), Mathf.Max(.1f, range.x, range.y));

    /// <summary>Computes onset and end times of each stimulus for a staggered section.</summary>
    void ScheduleSection()
    {
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        float onset = 0f, lastEnd = 0f;
        int durationOffset = random.Next(3);
        for (int i = 0; i < SectionCount; i++)
        {
            int band = (i + durationOffset) % 3;
            float duration = Mathf.Lerp(Mathf.Max(.1f, visibleSeconds.x),
                Mathf.Max(.1f, visibleSeconds.x, visibleSeconds.y), (band + Between(0f, 1f)) / 3f);
            starts[i] = onset;
            ends[i] = onset + duration;
            lastEnd = Mathf.Max(lastEnd, ends[i]);
            onset += SampleRange(onsetSpacing);
        }
        sectionSeconds = lastEnd + SampleRange(quietSeconds);
    }


    /// <summary>Updates stimulus visibility and positions once per policy decision so every raycast sees the same phase.</summary>
    public void PrepareDecision()
    {
        if (!running) return;
        if (sectionBounds)
        {
            if (placeInWorld) PlaceSection();
            if (staggeredPresentation)
            {
                for (int i = 0; i < SectionCount; i++)
                {
                    var point = points[order[i]];
                    if (clock >= starts[i] && clock < ends[i] && !point.gameObject.activeSelf)
                        PlacePoint(i, point);
                    else if (clock >= ends[i] && point.gameObject.activeSelf)
                    {
                        point.gameObject.SetActive(false);
                        if (layout == Layout.Occluded && i == 0) screen.SetActive(false);
                    }
                }
                Physics.SyncTransforms();
            }
            return;
        }
        Vector3 origin = vision.eyes.position;
        Quaternion frame = neutralFrame.rotation;
        bool gap = clock >= .8f * trialSeconds;
        for (int i = 0; i < points.Length; i++)
        {
            if (!worldAnchored || placeInWorld)
                points[i].transform.position = origin + frame * offsets[i];
            bool vanish = i == 0 && (activeStage == 3 || activeStage == 6) && clock >= .4f * trialSeconds;
            points[i].gameObject.SetActive(present[i] && !vanish && !gap);
        }
        if (!worldAnchored || placeInWorld)
            screen.transform.SetPositionAndRotation(origin + frame * offsets[0] * .5f, frame);
        placeInWorld = false;
        screen.SetActive(coverA && !gap && (activeStage != 4 || clock < .5f * trialSeconds));
        Physics.SyncTransforms();
    }

    /// <summary>Hides all stimuli and places the ones of the new section.</summary>
    void PlaceSection()
    {
        placeInWorld = false;
        screen.SetActive(false);
        foreach (var point in points) point.gameObject.SetActive(false);
        if (layout == Layout.Empty) return;

        important = random.Next(SectionCount);
        if (staggeredPresentation) return;
        for (int i = 0; i < SectionCount; i++) PlacePoint(i, points[i]);
        Physics.SyncTransforms();
    }

    /// <summary>Positions stimulus <paramref name="i"/> according to the layout and its offset.</summary>
    void PlacePoint(int i, MVisualInterest point)
    {
        Vector3 origin = vision.eyes.position;
        int band = layout == Layout.Middle ? 1 : layout == Layout.Far ? 2 :
            layout == Layout.Outside ? 3 : layout == Layout.Mixed ? (i == 0 ? 0 : 2) :
            layout == Layout.Single ? random.Next(3) : 0;
        float low = band == 0 ? vision.Near * .4f : band == 1 ? vision.Near :
            band == 2 ? vision.Middle : vision.range + .5f;
        float high = band == 0 ? vision.Near : band == 1 ? vision.Middle :
            band == 2 ? vision.range : low + outsideBandWidth;
        for (int attempt = 0; attempt < 48; attempt++)
        {
            float yaw = Between(-.42f, .42f) * vision.horizontalFov;
            if (layout == Layout.Occluded)
                yaw = (i == 0 ? -1f : 1f) * Between(.2f, .38f) * vision.horizontalFov;
            if (layout == Layout.Passing) yaw = Between(.28f, .45f) * vision.horizontalFov;
            Vector3 offset = neutralFrame.rotation * Quaternion.Euler(Between(-8f, 8f), yaw, 0f)
                * Vector3.forward * Between(low, high);
            Vector3 location = origin + offset;
            Bounds interior = sectionBounds.bounds;
            interior.Expand(-.6f);
            if (!interior.Contains(location) || Physics.CheckSphere(location, .3f,
                vision.obstacleLayers, QueryTriggerInteraction.Ignore)) continue;
            bool overlap = false;
            for (int j = 0; j < points.Length; j++)
                if (points[j].gameObject.activeSelf &&
                    Vector3.Distance(location, points[j].transform.position) < .6f) overlap = true;
            if (overlap) continue;
            point.priority = layout == Layout.Far ? (i == important ? 10 : 1) : random.Next(1, 11);
            point.transform.position = location;
            point.gameObject.SetActive(true);
            if (layout == Layout.Occluded && i == 0)
            {
                screen.transform.SetPositionAndRotation(origin + offset * .65f,
                    Quaternion.LookRotation(offset));
                screen.SetActive(true);
            }
            break;
        }
    }

    /// <summary>Advances the section clock.</summary>
    void FixedUpdate()
    {
        if (!running) return;
        clock += Time.fixedDeltaTime;
        if (clock >= sectionSeconds)
        {
            clock -= sectionSeconds;
            Sample();
        }
    }

    /// <summary>Hides every stimulus.</summary>
    void OnDisable()
    {
        running = false;
        if (points != null) foreach (var point in points) if (point) point.gameObject.SetActive(false);
        if (screen) screen.SetActive(false);
    }
}
