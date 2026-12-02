using UnityEngine;

/// <summary>
/// Planting plot in the VR experiment: accepts seeds poured from above, grows grass clumps over
/// <see cref="growSeconds"/>, and shortens them as the manatee grazes.
/// </summary>
[RequireComponent(typeof(MGrassPatch))]
public sealed class MVRSeedPlot : MonoBehaviour
{
    /// <summary>Grazing area of the plot.</summary>
    [SerializeField] BoxCollider grassArea;
    /// <summary>Parent of the grass clumps that grow and get eaten.</summary>
    [SerializeField] Transform shoots;
    /// <summary>Visible sprout the manatee notices once grass has grown.</summary>
    [SerializeField] MVisualInterest interest;
    /// <summary>Particles played when seeds land.</summary>
    [SerializeField] ParticleSystem scatteredSeeds;
    /// <summary>Seconds for the grass to grow.</summary>
    [SerializeField, Min(0.5f)] float growSeconds = 5f;
    /// <summary>Maximum height above the plot from which seeds are accepted.</summary>
    [SerializeField, Min(0.5f)] float pourHeight = 2.6f;
    /// <summary>Total grazing time needed to eat all the grass.</summary>
    [SerializeField, Min(1f)] float grazingSeconds = 10f;

    Transform[] clumps;
    Vector3[] matureScales;
    float startedAt, nextVisit;
    float coverage, visibleCoverage;
    bool planted, growing;

    /// <summary>Grazing area.</summary>
    internal BoxCollider Area => grassArea;
    /// <summary>Visible sprout.</summary>
    internal MVisualInterest Interest => interest;
    /// <summary>Centre of the plot on the floor.</summary>
    internal Vector3 FloorCenter => grassArea.transform.TransformPoint(
        new Vector3(grassArea.center.x, 0f, grassArea.center.z));
    /// <summary>True when grass has finished growing.</summary>
    internal bool IsReady => planted && !growing;
    /// <summary>True after seeds were sown.</summary>
    internal bool IsPlanted => planted;
    /// <summary>True when the plot is ready and its revisit cooldown has elapsed.</summary>
    internal bool CanVisit(float now) => IsReady && now >= nextVisit;

    /// <summary>Caches the clumps and hides them.</summary>
    void Awake()
    {
        clumps = new Transform[shoots.childCount];
        matureScales = new Vector3[clumps.Length];
        for (int index = 0; index < clumps.Length; index++)
        {
            clumps[index] = shoots.GetChild(index);
            matureScales[index] = clumps[index].localScale;
        }
        shoots.gameObject.SetActive(false);
        grassArea.enabled = false;
        interest.available = false;
    }

    /// <summary>Accepts seeds only from above a fresh plot and within the configured pour height.</summary>
    internal bool TrySow(Vector3 from)
    {
        if (planted || clumps.Length == 0) return false;
        Vector3 local = grassArea.transform.InverseTransformPoint(from) - grassArea.center;
        Vector3 half = grassArea.size * 0.5f;
        float height = from.y - FloorCenter.y;
        if (height < 0f || height > pourHeight || Mathf.Abs(local.x) > half.x || Mathf.Abs(local.z) > half.z)
            return false;

        planted = growing = true;
        startedAt = Time.time;
        coverage = visibleCoverage = 1f;
        shoots.gameObject.SetActive(true);
        for (int index = 0; index < clumps.Length; index++)
        {
            SetClumpHeight(index, 0.01f);
        }
        if (scatteredSeeds)
        {
            var particles = new ParticleSystem.EmitParams { position = from, applyShapeToPosition = true };
            scatteredSeeds.Emit(particles, 55);
        }
        return true;
    }

    /// <summary>Starts a 5 s cooldown before the plot can be visited again.</summary>
    internal void Visited(float now) => nextVisit = now + 5f;

    /// <summary>Position of the nearest remaining clump.</summary>
    internal Vector3 NearestGrowth(Vector3 position)
    {
        int index = NearestClump(position, float.PositiveInfinity);
        return index < 0 ? FloorCenter : clumps[index].position;
    }

    /// <summary>True when a clump is within <paramref name="reach"/>.</summary>
    internal bool HasGrowthNear(Vector3 contact, float reach) =>
        IsReady && NearestClump(contact, reach * reach) >= 0;

    /// <summary>Finds a clump in front of the mouth.</summary>
    internal bool TryFindGrowthAhead(Vector3 mouth, Vector3 forward, out Vector3 target)
    {
        int index = NearestClump(mouth, 0.85f * 0.85f, forward);
        target = index >= 0 ? clumps[index].position : default;
        return IsReady && index >= 0;
    }

    /// <summary>Reduces coverage when the bite is within reach of a grass clump.</summary>
    internal bool GrazeAt(Vector3 contact, float biteSeconds, float reach)
    {
        if (!HasGrowthNear(contact, reach) || coverage <= 0f) return false;
        coverage = Mathf.Max(0f, coverage - biteSeconds / grazingSeconds);
        return true;
    }

    /// <summary>Index of the nearest clump (optionally in front).</summary>
    int NearestClump(Vector3 contact, float bestDistance, Vector3 forward = default)
    {
        int nearest = -1;
        for (int index = 0; index < clumps.Length; index++)
        {
            Vector3 offset = clumps[index].position - contact;
            offset.y = 0f;
            float distance = offset.x * offset.x + offset.z * offset.z;
            if (distance >= bestDistance || Vector3.Dot(offset, forward) < 0f) continue;
            nearest = index;
            bestDistance = distance;
        }
        return nearest;
    }

    /// <summary>Scales a clump to a fraction of its mature height.</summary>
    void SetClumpHeight(int index, float height)
    {
        clumps[index].gameObject.SetActive(height > 0f);
        clumps[index].localScale = Vector3.Scale(matureScales[index], new Vector3(1f, height, 1f));
    }

    /// <summary>Animates growth.</summary>
    void Update()
    {
        if (!planted) return;
        if (!growing)
        {
            UpdateGrazedHeight();
            return;
        }
        float age = Mathf.Clamp01((Time.time - startedAt) / growSeconds);
        for (int index = 0; index < clumps.Length; index++)
            SetClumpHeight(index, Mathf.Max(0.01f, MBodyRollPose.Ease(age * 1.3f - 0.3f * index / clumps.Length)));
        if (age < 1f) return;
        growing = false;
        grassArea.enabled = true;
        interest.available = true;
    }

    /// <summary>Shrinks the clumps according to the remaining coverage.</summary>
    void UpdateGrazedHeight()
    {
        if (visibleCoverage <= coverage) return;
        visibleCoverage = Mathf.MoveTowards(visibleCoverage, coverage, Time.deltaTime * 1.15f / grazingSeconds);
        for (int index = 0; index < clumps.Length; index++)
            SetClumpHeight(index, visibleCoverage);
        if (visibleCoverage > 0f) return;

        planted = false;
        grassArea.enabled = false;
        interest.available = false;
        shoots.gameObject.SetActive(false);
    }

    /// <summary>Context menu: sows the plot without a controller (testing).</summary>
    [ContextMenu("Test planting")]
    void PreviewSowing()
    {
        if (Application.isPlaying) TrySow(FloorCenter + Vector3.up * 0.5f);
    }
}
