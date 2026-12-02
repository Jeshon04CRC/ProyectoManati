using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Switches rendering settings and visibility for the selected lagoon look.</summary>
[ExecuteAlways]
public sealed class MManateeShowcaseLooks : MonoBehaviour
{
    [SerializeField] GameObject clearLagoon, greenLagoon;
    [SerializeField] GameObject greenDiffusion;
    [SerializeField] Light clearSun, greenSun;
    [SerializeField] GameObject lettuce, chard;
    [SerializeField] MLettuceFeedingVisual feeding;
    [SerializeField] MGrazingVisual grazing;
    [SerializeField] ParticleSystem clearFoodFragments, greenFoodFragments;
    [SerializeField] ParticleSystem clearGrassFragments, greenGrassFragments;
    [SerializeField] Color greenWaterFog = new Color(0.13f, 0.31f, 0.22f);
    [SerializeField] Color greenAirFog = new Color(0.56f, 0.65f, 0.48f);
    [SerializeField, Min(0f)] float greenWaterFogDensity = 0.076f;

    bool applied, appliedGreen;

    internal bool IsGreen => greenLagoon && greenLagoon.activeSelf;
    internal Color GreenWaterFog => greenWaterFog;
    internal Color GreenAirFog => greenAirFog;
    internal float GreenWaterFogDensity => greenWaterFogDensity;

    void OnEnable() => applied = false;

    void Update()
    {
        if (!clearLagoon || !greenLagoon) return;
        bool green = IsGreen;
        if (clearLagoon.activeSelf == green) clearLagoon.SetActive(!green);
        SetActive(lettuce, !green);
        SetActive(chard, green);
        SetActive(greenDiffusion, green && Application.IsPlaying(gameObject));

        if (!Application.IsPlaying(gameObject) || (applied && appliedGreen == green)) return;
        if (gameObject.scene == SceneManager.GetActiveScene())
            RenderSettings.sun = green ? greenSun : clearSun;
        if (feeding) feeding.UseFragments(green ? greenFoodFragments : clearFoodFragments);
        if (grazing) grazing.UseFragments(green ? greenGrassFragments : clearGrassFragments);
        applied = true;
        appliedGreen = green;
    }

    [ContextMenu("Show clear lagoon")]
    void ShowClearLagoon() => SetActive(greenLagoon, false);

    [ContextMenu("Show green lagoon")]
    void ShowGreenLagoon() => SetActive(greenLagoon, true);

    static void SetActive(GameObject item, bool active)
    {
        if (item && item.activeSelf != active) item.SetActive(active);
    }
}
