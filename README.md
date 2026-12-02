# ProyectoManati — How to build this project, step by step

[English](#english) · [Español](#español) · [User guide / Guía de uso](README_USAGE.md) · [Training results / Resultados](RESULTS.md)

---

## English

ProyectoManati is a Unity 6 virtual-reality experience for Meta Quest in which a simulated manatee swims in a
lagoon, avoids obstacles, looks at and listens to its surroundings, eats lettuce offered by the visitor, grazes on
seagrass that the visitor plants, rests and surfaces to breathe.

Swimming, obstacle avoidance, head gaze and auditory attention come from **one neural network** trained with
**Unity ML-Agents (PPO)**: the model **Manatee Activities Mixed 01** (`ManatiActividadesMixed01`). Feeding, grazing,
rest and breathing animations are rule-based C# scripts that take over the body when an activity starts and give
it back to the network afterwards.

```
               observations (76 values + 3 ray sensors)              actions (8 continuous)
 MSwimMotor ──┐                                                ┌─> effort, cadence, steering, vertical, paired flippers ─> MSwimMotor
 goal/target ─┼─> MObstacleAvoidanceAgent ──> ONNX policy ─────┼─> head yaw, head pitch ─────────────────────────────────> MHeadGazeController
 vision ──────┤   (base: ManateeLocomotionAgentBase)           └─> auditory attention ──────────────────────────────────> MAuditoryAttentionController
 hearing ─────┘
 MManateeActivities / MVRManateeExperiment / MManateeShowcase: move the goal and run feeding, grazing, rest, breathing
 Visual controllers (MBodyVisual, MTailVisual, MFlipperVisual, MGazeVisual, ...): animate the bones from the motor state
```

### 0. Before you start (only once)

If you received this project before its reorganization, **close Unity** and run, from the project folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\Reorganize-Project.ps1
```

It moves the scripts into their final folders, renames the art assets to English, keeps a single model and moves
everything that is no longer used to `Archive/`. Every `.meta` file moves with its asset, so no scene reference is
lost. `results/` is not touched. Add `-WhatIf` to preview the changes first.

### 1. Tools you need

| Tool | Version used | Notes |
| --- | --- | --- |
| Unity Hub + **Unity 6000.3.16f1** | 6000.3.16f1 | Modules **Android Build Support**, **Android SDK & NDK Tools**, **OpenJDK**. |
| C# IDE | Visual Studio 2022 / VS Code / Rider | Any IDE supported by Unity. |
| **Anaconda / Miniconda** | — | Python environment for training. |
| Python | **3.10.12** | |
| **ML-Agents (Python)** | **mlagents 1.1.0** | The trainer. |
| PyTorch | **2.14.1 (CPU)**, recorded in every `results/*/run_logs/training_status.json` | `train_manatee.py` fixes the ONNX export on PyTorch ≥ 2.9. |
| onnx, tensorboard | onnx 1.15.0 | Export and training curves. |
| Meta Quest | Quest 2 / 3 / Pro in developer mode | Plus a USB-C cable and `adb` (installed with the Android SDK). |
| PowerShell | 5.1 or 7 | For the commands in this guide. |

Unity packages (`Packages/manifest.json`):

| Package | Version | | Package | Version |
| --- | --- | --- | --- | --- |
| ML-Agents `com.unity.ml-agents` | **4.1.0** | | XR Interaction Toolkit | **3.5.1** |
| Universal RP | 17.3.0 | | XR Hands | 1.8.1 |
| Input System | 1.19.0 | | XR Plug-in Management | 4.6.0 |
| OpenXR | 1.17.1 | | Meta OpenXR `com.unity.xr.meta-openxr` | 2.5.1 |
| XR Core Utils | 2.6.0 | | AR Foundation | 6.5.0 |
| Composition Layers | 2.5.0 | | Android XR OpenXR | 1.3.1 |

### 2. Create the Unity project

1. In Unity Hub create a project with the **VR** template (Universal 3D) and Unity 6000.3.16f1.
2. **Window ▸ Package Manager**: install the packages above (for ML-Agents use *+ ▸ Install package by name*:
   `com.unity.ml-agents`, version `4.1.0`). From *XR Interaction Toolkit ▸ Samples* import **Starter Assets**,
   **Hands Interaction Demo** and **XR Device Simulator**.
3. **Edit ▸ Project Settings ▸ XR Plug-in Management**: on the Android tab enable **OpenXR** and the
   **Meta Quest** feature group, with the Oculus Touch controller profile. On the PC tab enable OpenXR (to preview with
   Quest Link or the XR Device Simulator).
4. **Player (Android)**: Scripting Backend **IL2CPP**, Target Architectures **ARM64**, Minimum and Target API level
   **34**, a package name such as `com.<you>.ManateeVR`. Active Input Handling: **Input System Package**.
5. **Tags and Layers** used by the scripts and sensors:
   * Tags: `Obstacle` (what the ray sensors detect), `Anchor`, `ManateeCamera`.
   * Layers: 3 `Floor` (walkable bottom), 4 `Water`, 6 `ObstacleLow`, 7 `ObstacleHigh`, 8 `Obstacle`.
6. Physics: the manatee's Rigidbody does **not** use gravity. Keep the default fixed timestep (0.02 s).

### 3. Project structure

```
Assets/Manatee/
├── Art/                    Materials, meshes, shaders, textures and the model (Models/Manatee/Manati.fbx)
├── Editor/
│   ├── Inspectors/         Custom inspectors (agent diagnostics, metrics, showcase buttons)
│   └── Verification/       Editor tests: MVRExperimentVerification, MAuditoryVerification
├── MLAgents/
│   ├── Configs/            0_ObstacleAvoidanceDescent.yaml, 1_ActivitiesSmooth.yaml … 4_ActivitiesMixed.yaml
│   ├── Models/             ManateeActivitiesMixed01.onnx   ← the model used by every scene
│   └── Tools/              train_manatee.py, prepare_locomotion_seed.py, summarize_locomotion.py
├── Scenes/                 01_LocomotionTraining, 02_LocomotionTesting, 03_ManateeVR
└── Scripts/
    ├── AI/Agents/          ManateeLocomotionAgentBase, MObstacleAvoidanceAgent, MTrainingDecisionRequester
    ├── AI/Perception/      Vision: MHeadGazeController, MVisualAttentionSensor, MVisualInterest
    │                       Audio:  MAuditoryAttentionController, MAuditorySensor, MAuditoryEmitter
    ├── Activities/         MManateeActivities, MLettuceFeeding, MBottomGrazing, MGrassPatch
    ├── Locomotion/         MSwimMotor, MBottomContact
    ├── Input/              MManualDriver (drive the motor from the Inspector)
    ├── Showcase/           MManateeShowcase, MManateeShowcaseCamera, MManateeShowcaseScenarios
    ├── Targets/            SmoothWanderingTarget
    ├── Training/           MAuditoryTrainingSetup, MAttentionScenarios, MTrainingActivityBreaks, ObstacleTrainingManager,
    │                       MBreathTrainingTask, MLocomotionTrainingActivities, MLocomotionMetrics
    ├── VR/                 MVRManateeExperiment, MVRLettuce, MVRSeedBag, MVRSeedPlot, XRGrabPhysicsLayers
    └── VisualControllers/  MBodyVisual, MTailVisual, MFlipperVisual, MGazeVisual, MBreathVisual, MGrazingVisual,
                            MLettuceFeedingVisual, MBellyUpRestVisual, MProneRestVisual, MUpwardPirouetteVisual, MBodyRollPose
Archive/                    Retired scripts, configs, models and notes (outside Assets, not compiled) — see Archive/README.md
Builds/ManateeVR.apk        Latest Quest build
results/                    Every ML-Agents training run (checkpoints, ONNX, TensorBoard logs, episode CSVs)
```

Every script has English XML documentation (`/// <summary>`). Hover a class, field or method in the IDE to read it.

### 4. Build the manatee rig

Import `Manati.fbx` with its textures and `Manatee.mat`, and build this hierarchy (it is the one in
`01_LocomotionTraining`, so you can also copy it from there):

```
ManateeRealistic
└── PhysicsRoot        Rigidbody (mass 1, no gravity, interpolate, continuous collision)
    │                  CapsuleCollider (radius 0.82, height 3.17, Z axis)
    │                  MSwimMotor, MBottomContact, MObstacleAvoidanceAgent, Behavior Parameters,
    │                  MTrainingDecisionRequester, MLocomotionMetrics, ObstacleTrainingManager,
    │                  MBottomGrazing, MLettuceFeeding, MManateeActivities,
    │                  MTrainingActivityBreaks (training scene only), MManualDriver (debug)
    ├── VisualPivot ─ ModelCorrection ─ Manati (FBX instance)
    ├── LowRays / MidRays / HighRays    RayPerceptionSensorComponent3D at three heights
    ├── Gaze           MVisualAttentionSensor, MHeadGazeController, MAttentionScenarios (training only)
    │   └── Neutral gaze frame          frame aligned with the resting eyes, NOT a child of the neck
    ├── VisualControllers               MBodyVisual, MTailVisual, MFlipperVisual, MGazeVisual, MBreathVisual,
    │                                   MUpwardPirouetteVisual, MBellyUpRestVisual, MGrazingVisual,
    │                                   MLettuceFeedingVisual, MProneRestVisual
    └── Camera (optional)
```

1. **Bones.** Assign the FBX bones to the visual controllers: body `Bone.004`, rear section `Bone.012`, the tail
   bones from base to tip in `MTailVisual`, neck and head in `MGazeVisual`, base and tip of each flipper in
   `MFlipperVisual`. `MBreathVisual` uses `Bone.005_end` as the nostrils when none is assigned. Each component logs
   a clear error if a bone is missing.
2. **Ray sensors** (three components named `LowRays`, `MidRays`, `HighRays`): Rays Per Direction **3** (7 rays),
   Max Ray Degrees **70**, Sphere Cast Radius **0.15**, Ray Length **10**, Detectable Tags `Obstacle`,
   Stacked Raycasts 1, Ray Layer Mask = the agent's *Spawn Obstacle Layers*. Each sensor adds 21 values.
3. **Behavior Parameters**: Behavior Name **`ManateeLocomotionAudioVisual`**, Vector Observation Size **76**,
   Stacked Vectors 1, **8 continuous** actions, 0 discrete branches, Use Child Sensors on.
4. **MTrainingDecisionRequester**: Decision Period **5**, Take Actions Between Decisions **on**.
5. **MObstacleAvoidanceAgent**: Max Step **0**; assign `Motor`, `Gaze`, *Training Target*, *Target Spawn Box*
   and optionally *Spawn Water Volume*; enable **Observe Target Relative Velocity** (28 locomotion values) and
   **Joint Auditory Policy**. On Play, `ObstacleTrainingManager` validates everything and explains any mistake in the
   Console.
6. To test the body without the network: disable the agent, enable `MManualDriver` and move its sliders in Play mode.

### 5. Build the training scene (01_LocomotionTraining)

1. A `Training` root with: the manatee rig; `TrainingTargetSpawnBox` (BoxCollider trigger where targets appear);
   `TrainingTarget` (small sphere with a trigger collider, outside the manatee hierarchy); `Surface` and
   `BreathSurface` (thin horizontal trigger just under the water surface: the breathing goal); a `Lettuce`; a
   `Grass plot` with `MGrassPatch`; three disabled `MVisualInterest` stimuli (Interest A, B, C) and an occluder for
   `MAttentionScenarios`.
2. The four arenas as separate objects (`Manatee_Training_Environments.fbx_Locomotion_Training`, `…_Rocks_…`,
   `…_Obstacles_…`, `…_Mixed_…`). Obstacles use the obstacle layers and the `Obstacle` tag; the floor uses `Floor`.
   **Only one arena is active at a time.**
3. A root object `Auditory training - scene 01` with **`MAuditoryTrainingSetup`**. On Play it adds hearing to the
   agent, creates the simulated sound source and sets the Behavior Type to Default, so the scene works with or
   without the Python trainer.

### 6. Train the model

1. Create the Python environment (Anaconda Prompt):

   ```powershell
   conda create -n manatee-ml python=3.10.12 -y
   conda activate manatee-ml
   pip install mlagents==1.1.0
   pip install torch --index-url https://download.pytorch.org/whl/cpu
   pip install onnx==1.15.0 tensorboard
   mlagents-learn --help
   ```

2. Start the trainer **from the project root** with Unity **out of Play mode**. When it prints
   *"Start training by pressing the Play button in the Unity Editor"*, press **Play** in scene 01.
   Use `train_manatee.py` instead of `mlagents-learn` (same arguments; it fixes the ONNX export on recent PyTorch).
   Stop with **Ctrl+C** once: the checkpoint and `<behavior>.onnx` are written to `results/<run-id>/`.

3. The pipeline that produced the final model (`$t = 'Assets/Manatee/MLAgents'`):

   ```powershell
   $t = 'Assets/Manatee/MLAgents'
   # Stage 0 – Descent: 28 obs / 5 actions. Scene setup is described at the top of the YAML.
   #   Arena Locomotion, then enable Rocks, Obstacles and Mixed, resuming with a larger max_steps each time.
   python "$t/Tools/train_manatee.py" "$t/Configs/0_ObstacleAvoidanceDescent.yaml" --run-id=DescensoMarcha01 --initialize-from=ManateeAvoidanceMix
   python "$t/Tools/train_manatee.py" "$t/Configs/0_ObstacleAvoidanceDescent.yaml" --run-id=DescensoMarcha01 --resume

   # Seed: transfers the swimmer (28/5) into the joint architecture (76/8) and checks the first 5 actions match.
   python "$t/Tools/prepare_locomotion_seed.py" --source results/Descenso/DescensoMarcha01_LocomotionSolo --destination results/MySeed01

   # Stages 1-4 – joint policy ManateeLocomotionAudioVisual (activate the arena named in each YAML)
   python "$t/Tools/train_manatee.py" "$t/Configs/1_ActivitiesSmooth.yaml" --run-id=ManatiActividadesSuave01 --initialize-from=DescensoMarcha01_SemillaActividades
   python "$t/Tools/train_manatee.py" "$t/Configs/2_ActivitiesRocks.yaml"
   python "$t/Tools/train_manatee.py" "$t/Configs/3_ActivitiesObstacle.yaml"
   python "$t/Tools/train_manatee.py" "$t/Configs/4_ActivitiesMixed.yaml"
   ```

   | Stage | Arena active in scene 01 | Initialized from | Steps |
   | --- | --- | --- | ---: |
   | 0 Descent | Locomotion → +Rocks → +Obstacles → +Mixed | `ManateeAvoidanceMix` | 4,000,000 |
   | 1 Smooth | Locomotion | activities seed | 1,000,000 |
   | 2 Rocks | Rocks | Smooth | 1,000,000 |
   | 3 Obstacle | Obstacles | Rocks | 1,000,000 |
   | 4 **Mixed** | Mixed | Obstacle | 1,000,000 |

   Configs 2–4 contain their own `run_id` and `initialize_from`. Those runs already exist in `results/`, so
   **change the run id** (YAML or `--run-id=…`) to train again without overwriting them. Stage 1 originally started
   from an intermediate run (`ManatiActividadesRevisado01`) that was not archived; the command above uses the archived
   seed `results/DescensoMarcha01_SemillaActividades` instead.

4. Training curves: `tensorboard --logdir results`, then open http://localhost:6006.

### 7. Use the trained model in the scenes

1. Copy `results/<run-id>/ManateeLocomotionAudioVisual.onnx` into `Assets/Manatee/MLAgents/Models/`.
   To keep every scene reference, **overwrite `ManateeActivitiesMixed01.onnx`** (same GUID). Otherwise drag the new
   file into each agent's *Behavior Parameters ▸ Model*.
2. Behavior Type **Inference Only**, *Deterministic Inference* on.

### 8. Showcase and VR scenes

* **02_LocomotionTesting** (desktop showcase): two copies of the rig (Clear lagoon and Green lagoon). Each has
  `MManateeShowcase` (route = an invisible `SmoothWanderingTarget`, lettuce serving spots, water surface) and an
  `MManateeShowcaseCamera`. A root `Lagoon scenarios` with `MManateeShowcaseScenarios` keeps only one lagoon active.
* **03_ManateeVR** (the app): the rig with `MAuditorySensor` + `MAuditoryAttentionController` and **without** the
  training components; `MVRManateeExperiment` (references: XR Origin, swimmer, activities, wandering target,
  `BreathSurface`, lettuces, plots, water renderer); `Experiment stations` with the lettuce basket (each lettuce has
  `MVRLettuce` + `XRGrabInteractable`), the grass seed bag (`MVRSeedBag`) and three `Planting area` objects
  (`MGrassPatch` + `MVRSeedPlot`); the XR Origin from the XRI Starter Assets with `XRGrabPhysicsLayers` so the hands
  can grab objects on the project's own physics layers.

### 9. Build for Meta Quest

1. **File ▸ Build Profiles ▸ Android**: scene list = only `Assets/Manatee/Scenes/03_ManateeVR.unity`; Switch Platform.
2. Connect the headset (developer mode on, accept USB debugging) and press **Build** (or **Build And Run**).
3. Manual install: `adb install -r Builds/ManateeVR.apk`. The app appears under *Unknown sources* on the headset.

### 10. Verify

* Compile check without opening the editor (Unity must be closed):
  `& "C:\Program Files\Unity\Hub\Editor\6000.3.16f1\Editor\Unity.exe" -batchmode -nographics -quit -projectPath . -logFile compile.log`
* In the editor: **Manatee ▸ Verify VR experiment** (plays scene 03 and tests lettuce, seeds, grazing, rest and
  breathing) and **Manatee ▸ Scene 01 training ▸ Verify joint policy in Play mode**.

### 11. Script reference

| Script | Role |
| --- | --- |
| `ManateeLocomotionAgentBase` | Base ML-Agents agent: locomotion observations/actions, target spawning and pursuit, capture, rewards, metrics, training activities, evaluation mode for scripted scenes. |
| `MObstacleAvoidanceAgent` | The agent used in every scene: obstacle-aware spawning, collision cost, and the gaze + hearing channels (76 observations / 8 actions). |
| `MTrainingDecisionRequester` | Pauses decisions while a rule-based activity owns the body. |
| `MHeadGazeController` | Learned head gaze: 36 observations, yaw/pitch actions, attention shaping reward. |
| `MVisualAttentionSensor`, `MVisualInterest` | Simulated eyesight (range, field of view, occlusion) and the objects that can be seen. |
| `MAuditoryAttentionController`, `MAuditorySensor`, `MAuditoryEmitter` | Simulated hearing: 12 observations, attention action and reward; distance-based loudness. |
| `MSwimMotor`, `MBottomContact` | Swimming physics, bottom walking, landing, takeoff, breathing breach; walkable-floor contacts. |
| `MManateeActivities` | Rule-based activities: lettuce, grazing, rest, seeking air, breathing. |
| `MLettuceFeeding`, `MBottomGrazing`, `MGrassPatch` | Feeding sequence, grazing state, grass areas. |
| `MAuditoryTrainingSetup`, `MAttentionScenarios` | Scene 01 setup for the joint policy and simulated sounds; visual stimuli curriculum. |
| `MTrainingActivityBreaks`, `MBreathTrainingTask`, `MLocomotionTrainingActivities` | Food, rest and breathing tasks during training. |
| `ObstacleTrainingManager` | Setup validation, reachability grid for spawning, collision cost. |
| `MLocomotionMetrics` | Per-episode metrics and CSV export. |
| `MVRManateeExperiment` | VR experiment controller (visitor, lettuce, planting, grazing, rest, breathing). |
| `MVRLettuce`, `MVRSeedBag`, `MVRSeedPlot`, `XRGrabPhysicsLayers` | VR interactables. |
| `MManateeShowcase`, `MManateeShowcaseCamera`, `MManateeShowcaseScenarios` | Desktop showcase (scene 02). |
| `SmoothWanderingTarget` | Invisible wandering goal. |
| `MManualDriver` | Drive the motor from the Inspector for tests. |
| Visual controllers | Bone animation from the motor state: body, tail, flippers, gaze, breathing, grazing, feeding, rests, pirouette. |

---

## Español

ProyectoManati es una experiencia de realidad virtual en Unity 6 para Meta Quest en la que un manatí simulado nada
en una laguna, esquiva obstáculos, mira y escucha a su alrededor, come la lechuga que le ofrece el visitante, pasta
en el zacate que el visitante siembra, descansa y sube a respirar.

El nado, la evasión de obstáculos, la mirada y la atención auditiva salen de **una sola red neuronal** entrenada con
**Unity ML-Agents (PPO)**: el modelo **Manatee Activities Mixed 01** (`ManatiActividadesMixed01`). Comer, pastar,
descansar y respirar son scripts de C# basados en reglas que toman el cuerpo al empezar la actividad y se lo devuelven
a la red al terminar. El diagrama de la sección en inglés muestra qué entra y qué sale de la red.

### 0. Antes de empezar (una sola vez)

Si recibiste el proyecto antes de su reorganización, **cierra Unity** y ejecuta desde la carpeta del proyecto:

```powershell
powershell -ExecutionPolicy Bypass -File .\Reorganize-Project.ps1
```

Mueve los scripts a sus carpetas finales, renombra los assets de arte al inglés, deja un solo modelo y mueve a
`Archive/` todo lo que ya no se usa. Cada `.meta` se mueve con su asset, así que ninguna escena pierde referencias.
`results/` no se toca. Con `-WhatIf` ves los cambios antes de aplicarlos.

### 1. Herramientas necesarias

| Herramienta | Versión usada | Notas |
| --- | --- | --- |
| Unity Hub + **Unity 6000.3.16f1** | 6000.3.16f1 | Módulos **Android Build Support**, **Android SDK & NDK Tools**, **OpenJDK**. |
| IDE de C# | Visual Studio 2022 / VS Code / Rider | |
| **Anaconda / Miniconda** | — | Entorno de Python para entrenar. |
| Python | **3.10.12** | |
| **ML-Agents (Python)** | **mlagents 1.1.0** | El entrenador. |
| PyTorch | **2.14.1 (CPU)**, registrado en cada `training_status.json` | `train_manatee.py` corrige la exportación ONNX en PyTorch ≥ 2.9. |
| onnx, tensorboard | onnx 1.15.0 | |
| Meta Quest | Quest 2 / 3 / Pro en modo desarrollador | Cable USB-C y `adb` (viene con el Android SDK). |
| PowerShell | 5.1 o 7 | |

Paquetes de Unity (`Packages/manifest.json`): **ML-Agents 4.1.0**, **XR Interaction Toolkit 3.5.1**, URP 17.3.0,
Input System 1.19.0, OpenXR 1.17.1, **Meta OpenXR 2.5.1**, XR Hands 1.8.1, XR Plug-in Management 4.6.0,
XR Core Utils 2.6.0, AR Foundation 6.5.0, Composition Layers 2.5.0, Android XR OpenXR 1.3.1.

### 2. Crear el proyecto de Unity

1. En Unity Hub crea un proyecto con la plantilla **VR** (Universal 3D) y Unity 6000.3.16f1.
2. **Window ▸ Package Manager**: instala los paquetes (ML-Agents con *+ ▸ Install package by name* →
   `com.unity.ml-agents`, versión `4.1.0`). En *XR Interaction Toolkit ▸ Samples* importa **Starter Assets**,
   **Hands Interaction Demo** y **XR Device Simulator**.
3. **Project Settings ▸ XR Plug-in Management**: en Android activa **OpenXR** y el grupo **Meta Quest** con el perfil
   de controles Oculus Touch. En PC activa OpenXR (para probar con Quest Link o con el XR Device Simulator).
4. **Player (Android)**: Scripting Backend **IL2CPP**, arquitectura **ARM64**, nivel de API mínimo y objetivo **34**,
   nombre de paquete como `com.<tu>.ManateeVR`, Active Input Handling: **Input System Package**.
5. **Tags y Layers**: tags `Obstacle` (lo que detectan los rayos), `Anchor`, `ManateeCamera`; layers 3 `Floor`
   (fondo caminable), 4 `Water`, 6 `ObstacleLow`, 7 `ObstacleHigh`, 8 `Obstacle`.
6. Física: el Rigidbody del manatí **no** usa gravedad. Fixed timestep por defecto (0,02 s).

### 3. Estructura del proyecto

```
Assets/Manatee/
├── Art/                    Materiales, mallas, shaders, texturas y el modelo (Models/Manatee/Manati.fbx)
├── Editor/                 Inspectors/ (inspectores personalizados)  Verification/ (pruebas del editor)
├── MLAgents/
│   ├── Configs/            0_ObstacleAvoidanceDescent.yaml, 1_ActivitiesSmooth.yaml … 4_ActivitiesMixed.yaml
│   ├── Models/             ManateeActivitiesMixed01.onnx   ← el modelo que usan todas las escenas
│   └── Tools/              train_manatee.py, prepare_locomotion_seed.py, summarize_locomotion.py
├── Scenes/                 01_LocomotionTraining, 02_LocomotionTesting, 03_ManateeVR
└── Scripts/                AI/Agents, AI/Perception (Vision, Audio), Activities, Locomotion, Input, Showcase,
                            Targets, Training, VR, VisualControllers
Archive/                    Scripts, configs, modelos y notas retirados (fuera de Assets, no se compilan)
Builds/ManateeVR.apk        Última compilación para Quest
results/                    Todos los entrenamientos de ML-Agents (checkpoints, ONNX, TensorBoard, CSV)
```

Todos los scripts tienen documentación XML en inglés (`/// <summary>`): pasa el cursor sobre una clase, campo o
método en el IDE para leerla. La lista de cada carpeta está en la sección 3 en inglés.

### 4. Armar el rig del manatí

Importa `Manati.fbx` con sus texturas y `Manatee.mat`, y arma la jerarquía del diagrama de la sección 4 en inglés
(es la de `01_LocomotionTraining`; también puedes copiarla de ahí):

* `PhysicsRoot`: Rigidbody (masa 1, sin gravedad, interpolación, colisión continua) y CapsuleCollider (radio 0,82,
  alto 3,17, eje Z), con `MSwimMotor`, `MBottomContact`, `MObstacleAvoidanceAgent`, Behavior Parameters,
  `MTrainingDecisionRequester`, `MLocomotionMetrics`, `ObstacleTrainingManager`, `MBottomGrazing`, `MLettuceFeeding`,
  `MManateeActivities`, `MTrainingActivityBreaks` (solo entrenamiento) y `MManualDriver` (depuración).
* Hijos: `VisualPivot` (con el FBX), `LowRays`/`MidRays`/`HighRays`, `Gaze` (sensor visual, controlador de mirada y,
  en entrenamiento, `MAttentionScenarios`), `VisualControllers` (todos los controladores visuales) y una cámara opcional.

1. **Huesos**: cuerpo `Bone.004`, sección trasera `Bone.012`, cola de la base a la punta en `MTailVisual`, cuello y
   cabeza en `MGazeVisual`, base y punta de cada aleta en `MFlipperVisual`. `MBreathVisual` usa `Bone.005_end` como
   fosas nasales si no se asigna otra. Cada componente avisa en la consola si falta un hueso.
2. **Sensores de rayos** (`LowRays`, `MidRays`, `HighRays`): 3 rayos por dirección (7 rayos), 70°, radio 0,15,
   longitud 10, tag detectable `Obstacle`, máscara igual a *Spawn Obstacle Layers* del agente. Cada uno aporta 21 valores.
3. **Behavior Parameters**: nombre **`ManateeLocomotionAudioVisual`**, **76** observaciones, **8 acciones continuas**,
   0 ramas discretas, Use Child Sensors activado.
4. **MTrainingDecisionRequester**: periodo de decisión **5**, Take Actions Between Decisions activado.
5. **MObstacleAvoidanceAgent**: Max Step 0; asigna `Motor`, `Gaze`, *Training Target*, *Target Spawn Box* y
   opcionalmente *Spawn Water Volume*; activa **Observe Target Relative Velocity** y **Joint Auditory Policy**. Al dar
   Play, `ObstacleTrainingManager` valida todo y explica cualquier error en la consola.
6. Para probar el cuerpo sin la red: desactiva el agente, activa `MManualDriver` y mueve sus controles en Play.

### 5. Armar la escena de entrenamiento (01_LocomotionTraining)

1. Un objeto `Training` con: el rig; `TrainingTargetSpawnBox` (BoxCollider trigger donde aparecen los objetivos);
   `TrainingTarget` (esfera con collider trigger, fuera de la jerarquía del manatí); `Surface` y `BreathSurface`
   (trigger horizontal delgado justo bajo la superficie: el objetivo de respiración); una `Lettuce`; un `Grass plot`
   con `MGrassPatch`; tres estímulos `MVisualInterest` desactivados (Interest A, B, C) y un oclusor.
2. Las cuatro arenas como objetos separados (Locomotion, Rocks, Obstacles, Mixed). Los obstáculos usan las layers de
   obstáculo y el tag `Obstacle`; el fondo usa `Floor`. **Solo una arena activa a la vez.**
3. Un objeto `Auditory training - scene 01` con **`MAuditoryTrainingSetup`**: al dar Play añade la audición al agente,
   crea la fuente de sonido simulada y pone el Behavior Type en Default, así la escena funciona con o sin entrenador.

### 6. Entrenar el modelo

1. Crea el entorno de Python (Anaconda Prompt):

   ```powershell
   conda create -n manatee-ml python=3.10.12 -y
   conda activate manatee-ml
   pip install mlagents==1.1.0
   pip install torch --index-url https://download.pytorch.org/whl/cpu
   pip install onnx==1.15.0 tensorboard
   mlagents-learn --help
   ```

2. Lanza el entrenador **desde la raíz del proyecto** con Unity **fuera de Play**. Cuando diga
   *"Start training by pressing the Play button in the Unity Editor"*, pulsa **Play** en la escena 01. Usa
   `train_manatee.py` en lugar de `mlagents-learn` (mismos argumentos). Detén con **Ctrl+C** una sola vez: el
   checkpoint y el `.onnx` quedan en `results/<run-id>/`.

3. La secuencia que produjo el modelo final:

   ```powershell
   $t = 'Assets/Manatee/MLAgents'
   # Etapa 0 – Descenso: 28 observaciones / 5 acciones. La configuración de la escena está al inicio del YAML.
   #   Arena Locomotion; luego activa Rocks, Obstacles y Mixed, reanudando con un max_steps mayor cada vez.
   python "$t/Tools/train_manatee.py" "$t/Configs/0_ObstacleAvoidanceDescent.yaml" --run-id=DescensoMarcha01 --initialize-from=ManateeAvoidanceMix
   python "$t/Tools/train_manatee.py" "$t/Configs/0_ObstacleAvoidanceDescent.yaml" --run-id=DescensoMarcha01 --resume

   # Semilla: pasa el nadador (28/5) a la arquitectura conjunta (76/8) y comprueba que las 5 acciones coinciden.
   python "$t/Tools/prepare_locomotion_seed.py" --source results/Descenso/DescensoMarcha01_LocomotionSolo --destination results/MiSemilla01

   # Etapas 1-4 – política conjunta ManateeLocomotionAudioVisual (activa la arena que indica cada YAML)
   python "$t/Tools/train_manatee.py" "$t/Configs/1_ActivitiesSmooth.yaml" --run-id=ManatiActividadesSuave01 --initialize-from=DescensoMarcha01_SemillaActividades
   python "$t/Tools/train_manatee.py" "$t/Configs/2_ActivitiesRocks.yaml"
   python "$t/Tools/train_manatee.py" "$t/Configs/3_ActivitiesObstacle.yaml"
   python "$t/Tools/train_manatee.py" "$t/Configs/4_ActivitiesMixed.yaml"
   ```

   | Etapa | Arena activa en la escena 01 | Inicializada desde | Pasos |
   | --- | --- | --- | ---: |
   | 0 Descenso | Locomotion → +Rocks → +Obstacles → +Mixed | `ManateeAvoidanceMix` | 4.000.000 |
   | 1 Suave | Locomotion | semilla de actividades | 1.000.000 |
   | 2 Rocks | Rocks | Suave | 1.000.000 |
   | 3 Obstacle | Obstacles | Rocks | 1.000.000 |
   | 4 **Mixed** | Mixed | Obstacle | 1.000.000 |

   Las configuraciones 2–4 traen su propio `run_id` e `initialize_from`. Esos entrenamientos ya existen en `results/`:
   **cambia el run id** para reentrenar sin sobrescribirlos. La etapa 1 original partió de una corrida intermedia
   (`ManatiActividadesRevisado01`) que no se archivó; el comando usa la semilla archivada
   `results/DescensoMarcha01_SemillaActividades`.

4. Curvas: `tensorboard --logdir results` y abre http://localhost:6006.

### 7. Usar el modelo en las escenas

1. Copia `results/<run-id>/ManateeLocomotionAudioVisual.onnx` a `Assets/Manatee/MLAgents/Models/`. Para conservar las
   referencias de todas las escenas, **sobrescribe `ManateeActivitiesMixed01.onnx`** (mismo GUID); si no, arrastra el
   archivo nuevo a *Behavior Parameters ▸ Model* de cada agente.
2. Behavior Type **Inference Only** con *Deterministic Inference* activado.

### 8. Escenas de exhibición y de VR

* **02_LocomotionTesting** (exhibición en escritorio): dos copias del rig (Laguna clara y Laguna verde), cada una con
  `MManateeShowcase` (ruta invisible `SmoothWanderingTarget`, puntos para servir la lechuga, superficie del agua) y
  `MManateeShowcaseCamera`. Un objeto `Lagoon scenarios` con `MManateeShowcaseScenarios` deja activa una sola laguna.
* **03_ManateeVR** (la app): el rig con `MAuditorySensor` + `MAuditoryAttentionController` y **sin** componentes de
  entrenamiento; `MVRManateeExperiment`; las `Experiment stations` (canasta con lechugas `MVRLettuce` +
  `XRGrabInteractable`, bolsa de semillas `MVRSeedBag`, tres `Planting area` con `MGrassPatch` + `MVRSeedPlot`); y el
  XR Origin de los Starter Assets con `XRGrabPhysicsLayers` para que las manos agarren objetos en las layers del proyecto.

### 9. Compilar para Meta Quest

1. **File ▸ Build Profiles ▸ Android**: solo la escena `Assets/Manatee/Scenes/03_ManateeVR.unity`; Switch Platform.
2. Conecta el visor (modo desarrollador, acepta la depuración USB) y pulsa **Build** o **Build And Run**.
3. Instalación manual: `adb install -r Builds/ManateeVR.apk`. La app aparece en *Orígenes desconocidos*.

### 10. Verificar

* Compilación sin abrir el editor (con Unity cerrado):
  `& "C:\Program Files\Unity\Hub\Editor\6000.3.16f1\Editor\Unity.exe" -batchmode -nographics -quit -projectPath . -logFile compile.log`
* En el editor: **Manatee ▸ Verify VR experiment** (reproduce la escena 03 y prueba lechuga, semillas, pastoreo,
  descanso y respiración) y **Manatee ▸ Scene 01 training ▸ Verify joint policy in Play mode**.

### 11. Referencia rápida de scripts

| Script | Función |
| --- | --- |
| `ManateeLocomotionAgentBase` | Agente base: observaciones y acciones de nado, aparición de objetivos, captura, recompensas, métricas, actividades de entrenamiento y modo evaluación. |
| `MObstacleAvoidanceAgent` | El agente de todas las escenas: evasión, costo por choque, canales de mirada y audición (76 obs / 8 acciones). |
| `MHeadGazeController`, `MVisualAttentionSensor`, `MVisualInterest` | Mirada aprendida, visión simulada y objetos visibles. |
| `MAuditoryAttentionController`, `MAuditorySensor`, `MAuditoryEmitter` | Audición simulada. |
| `MSwimMotor`, `MBottomContact` | Física de nado y caminata en el fondo. |
| `MManateeActivities`, `MLettuceFeeding`, `MBottomGrazing`, `MGrassPatch` | Actividades por reglas: lechuga, pastoreo, descanso, respiración. |
| `MAuditoryTrainingSetup`, `MAttentionScenarios`, `MTrainingActivityBreaks`, `MBreathTrainingTask`, `MLocomotionTrainingActivities`, `ObstacleTrainingManager`, `MLocomotionMetrics` | Entrenamiento: configuración de la escena 01, estímulos, tareas, validación y métricas. |
| `MVRManateeExperiment`, `MVRLettuce`, `MVRSeedBag`, `MVRSeedPlot`, `XRGrabPhysicsLayers` | Experimento de VR e interactuables. |
| `MManateeShowcase`, `MManateeShowcaseCamera`, `MManateeShowcaseScenarios` | Exhibición de la escena 02. |
| `SmoothWanderingTarget`, `MManualDriver` | Objetivo invisible errante; manejo manual desde el Inspector. |
| Controladores visuales | Animan los huesos (cuerpo, cola, aletas, mirada, respiración, pastoreo, comer, descansos, pirueta). |
