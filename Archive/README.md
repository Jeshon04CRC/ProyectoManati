# Archive

Material that is **no longer used by any scene** of ProyectoManati. It lives outside `Assets/`, so Unity neither
imports nor compiles it, and nothing in the current build depends on it. It is kept for history and reproducibility.
The training runs themselves are still in `results/` (untouched).

| Folder | Contents | Why it was retired |
| --- | --- | --- |
| `LegacyScripts/` | `MLocomotionAgent`, `MHeadAttentionAgent`, `MProximityAttentionAgent`, `IManateeEvaluationAgent`, `ManateeComparisonManager`, `MAttentionTestCourse`, `TargetRespawnInFront`, `ManateeTargetInteraction`/`ManateeTargetContact`, `MManateeShowcaseLooks`, `OndasSubmarinas` | Agents and helpers of the discarded stages (separate locomotion / head-attention / proximity-attention policies, side-by-side comparison, throw-the-ball VR prototype, single-lagoon look switcher, unused light sway). None is referenced by scenes 01–03. |
| `LegacyEditorTools/` | Scene generators for scene 02 (`MManateeShowcaseSetup` partial class), legacy training setups and verifiers | One-shot migration tools whose output is already saved in the scenes, or tools for the retired agents. |
| `LegacyConfigs/` | `ManateeLocomotion.progressive/pursuit`, `ManateeSwimAndGaze`, `ManateeProximityAttention`, `ManateeLocomotionAudioVisual` | Trainer configs of the retired stages. Each archived run in `results/` also keeps its own `configuration.yaml`. |
| `LegacyModels/` | Older ONNX exports (`ManateeHeadAttention`, `ManateeLearnedAttention`, `ManateeSwimAndGaze`, `ManateeObstacleAvoidance`, `ManatiActividadesRevisadoVR`, `ManatiRespiracionVR`, a duplicate of the Mixed export) and the 50k-step export-recovery checkpoint | Not referenced by any scene. The deployed model is `Assets/Manatee/MLAgents/Models/ManateeActivitiesMixed01.onnx`. |
| `LegacyTools/` | `train_swim_gaze.py`, `verify_checkpoint_export.py` | Tools for the retired swim-and-gaze stage and for the old export failure. |
| `DevelopmentNotes/` | Working notes and verification logs written during development (mostly in Spanish) | Superseded by `README.md`, `README_USAGE.md` and `RESULTS.md`. |
| `SceneBackups/` | Two backups of `03_ManateeVR.unity` taken before the experiment and before the polish pass | Snapshots only. |

To bring a legacy script back, copy it into `Assets/` and let Unity create a new `.meta` file (scenes do not reference it).
