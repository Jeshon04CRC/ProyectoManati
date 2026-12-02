using UnityEditor;
using UnityEngine;

/// <summary>
/// Provides Play mode controls for requesting an action from the active lagoon showcase.
/// </summary>
[CustomEditor(typeof(MManateeShowcaseScenarios))]
public sealed class MManateeShowcaseScenariosEditor : Editor
{
    /// <summary>Draws buttons for Automatic, Rest, Graze and Breathe on the active lagoon's showcase.</summary>
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var scenarios = (MManateeShowcaseScenarios)target;
        var showcase = scenarios.GetComponentInChildren<MManateeShowcase>();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Manatee actions", EditorStyles.boldLabel);

        bool canControl = Application.isPlaying && showcase && showcase.isActiveAndEnabled;
        if (canControl)
            EditorGUILayout.LabelField("Current mode", ActionLabel(showcase.SelectedAction));
        else
            EditorGUILayout.LabelField("Available in Play mode with an active lagoon.");

        using (new EditorGUI.DisabledScope(!canControl))
        {
            foreach (MManateeShowcase.ActionMode action in System.Enum.GetValues(typeof(MManateeShowcase.ActionMode)))
            {
                if (GUILayout.Button(ActionLabel(action))) showcase.RequestAction(action);
            }
        }
    }

    /// <summary>Human-readable label of an action mode.</summary>
    static string ActionLabel(MManateeShowcase.ActionMode action) => action switch
    {
        MManateeShowcase.ActionMode.Rest => "Rest",
        MManateeShowcase.ActionMode.Graze => "Graze",
        MManateeShowcase.ActionMode.Breathe => "Breathe",
        _ => "Automatic"
    };
}
