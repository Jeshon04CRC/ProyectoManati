using UnityEngine;

/// <summary>
/// Scene 02 switch between the "Clear lagoon" and "Green lagoon" scenarios: guarantees that only one of them
/// is active, in Edit and Play mode. Use the component's context menu (⋮) to switch.
/// </summary>
[ExecuteAlways]
[DefaultExecutionOrder(-450)]
public sealed class MManateeShowcaseScenarios : MonoBehaviour
{
    /// <summary>Root objects of the two scenarios.</summary>
    [SerializeField] GameObject clearLagoon, greenLagoon;
    /// <summary>Scenario active in the previous frame.</summary>
    GameObject previous;

    /// <summary>Forgets the previous selection.</summary>
    void OnEnable() => previous = null;

    /// <summary>Deactivates one scenario if both became active.</summary>
    void Update()
    {
        if (!clearLagoon || !greenLagoon) return;
        if (clearLagoon.activeSelf && greenLagoon.activeSelf)
            Select(previous == greenLagoon ? clearLagoon : greenLagoon);
        previous = clearLagoon.activeSelf ? clearLagoon : greenLagoon.activeSelf ? greenLagoon : null;
    }

    /// <summary>Activates the clear lagoon.</summary>
    [ContextMenu("Show clear lagoon")]
    void ShowClear() => Select(clearLagoon);

    /// <summary>Activates the green lagoon.</summary>
    [ContextMenu("Show green lagoon")]
    void ShowGreen() => Select(greenLagoon);

    /// <summary>Activates the scenario that contains <paramref name="camera"/>.</summary>
    internal void SelectForCamera(Transform camera)
    {
        if (!clearLagoon || !greenLagoon) return;
        if (camera.IsChildOf(clearLagoon.transform)) Select(clearLagoon);
        else if (camera.IsChildOf(greenLagoon.transform)) Select(greenLagoon);
    }

    /// <summary>Activates <paramref name="selected"/> and deactivates the other scenario.</summary>
    void Select(GameObject selected)
    {
        if (!selected || !clearLagoon || !greenLagoon) return;
        var other = selected == clearLagoon ? greenLagoon : clearLagoon;
        if (other.activeSelf) other.SetActive(false);
        if (!selected.activeSelf) selected.SetActive(true);
        previous = selected;
    }
}
