# ProyectoManati — User guide

[English](#english) · [Español](#español) · [Build guide / Guía de construcción](README.md) · [Training results / Resultados](RESULTS.md)

---

## English

### What this project is and what was done

A Unity 6 VR experience for Meta Quest with an AI manatee. A single ML-Agents policy, **Manatee Activities Mixed 01**,
controls swimming, obstacle avoidance, head gaze and attention to sounds; C# rules run feeding, grazing, rest and
breathing. The visitor can offer lettuce and plant seagrass for the manatee.

In the cleanup of December 2026:

* Every script was reviewed, documented in English (XML `/// <summary>` on classes, fields and methods) and its
  remaining Spanish text (logs, tooltips, comments) translated. Scene objects and art assets were renamed to English.
* Code that no scene uses was moved to `Archive/` (outside `Assets/`): the old separate agents
  (`MLocomotionAgent`, `MHeadAttentionAgent`, `MProximityAttentionAgent`), the comparison manager, the prototype
  ball-throwing VR interaction, one-shot scene generators and their verifiers. Their dead branches were removed from
  the live scripts (for example the "separate head policy" mode of `MHeadGazeController`/`MObstacleAvoidanceAgent` and
  the single-target `Scan/Track` path of `MVisualAttentionSensor`). The behaviour of the three scenes is unchanged.
* Scripts were regrouped: `Activities/` (feeding, grazing), `Training/` (everything that only matters while training),
  `AI/Agents/`, `AI/Perception/`, `Locomotion/`, `VR/`, `Showcase/`, `VisualControllers/`.
* The three byte-identical copies of the deployed model were reduced to **one file**,
  `Assets/Manatee/MLAgents/Models/ManateeActivitiesMixed01.onnx` (SHA-256 `1AEDDA7F…3DF8`), used by scenes 01, 02 and 03.
* Training configs were renamed in pipeline order (`0_…` to `4_…`); old configs, models and notes went to `Archive/`.
  **`results/` was not modified.**

> If the folders still look like the old layout, close Unity and run `Reorganize-Project.ps1` once (see README.md, step 0).

### Open the project

1. Unity Hub ▸ *Add project from disk* ▸ select the `ProyectoManati` folder ▸ open with **Unity 6000.3.16f1**.
2. Wait for the import and compilation. The Console must show no red errors.

### Scenes

| Scene | Use it to | Model |
| --- | --- | --- |
| `03_ManateeVR` | The VR experience (the only scene in the build) | ManateeActivitiesMixed01, Inference Only |
| `02_LocomotionTesting` | Desktop showcase in two lagoons; watch the policy without a headset | ManateeActivitiesMixed01, Inference Only |
| `01_LocomotionTraining` | Train or inspect the training rig and arenas | ManateeActivitiesMixed01 as fallback when no trainer is connected |

### Play the VR experience (03_ManateeVR)

1. Install the app: `adb install -r Builds/ManateeVR.apk` (or build it, README.md step 9), then launch
   **ProyectoManati** from *Unknown sources* on the headset.
2. You start underwater facing the swimming area. Move with the **left thumbstick**, turn with the **right thumbstick**,
   grab with the **grip** button.
3. **Lettuce** – take a lettuce from the basket on the left. The manatee comes towards your hand; release or throw the
   lettuce in the water. It follows it, holds it with both flippers and eats it. The basket is restocked 18 s later.
4. **Seagrass** – pick up the seed bag on the right, hold the opening above one of the three bare plots (no more than
   2.6 m above it) and tip it so the opening points down, or press the trigger. Grass grows in about 5 s; the manatee
   swims to the plot, settles on its flippers and grazes (about 10 s of grazing empties a plot).
5. **Free behaviour** – leave it alone to watch it patrol, glance at you, rest (15–20 s) and surface to breathe every
   40–60 s (a meal in progress may delay the breath).

### Try it in the editor without a headset

* In scene 03, enable the `XR Device Simulator` object (child of `XR origin and simulator`) to move with keyboard and
  mouse. Press Play.
* Context menus (⋮ on the component, in Play mode): `MVRManateeExperiment` ▸ **Test breathing now**;
  `MVRSeedPlot` ▸ **Test planting**; `MBreathVisual` ▸ **Take a breath**.
* Scene 02: select `Lagoon scenarios` ▸ context menu **Show clear lagoon** / **Show green lagoon**. In Play mode its
  Inspector shows buttons **Automatic, Rest, Graze, Breathe** for the active lagoon.
* Manual driving: on a rig, disable `MObstacleAvoidanceAgent`, enable `MManualDriver` and move *effort, frequency,
  steering, vertical, paired flippers*, or tick *pirouette once*, *rest belly up*, *rest pose* or *eat lettuce once*.

### Train

Full instructions: README.md, step 6. In short: activate the Python environment, run
`python Assets/Manatee/MLAgents/Tools/train_manatee.py <config.yaml> --run-id=<new-id>` from the project root, then
press Play in scene 01 with the arena named in the config active. Results go to `results/<new-id>/`.

### Read training results

```powershell
conda activate manatee-ml
tensorboard --logdir results                       # curves of every run, http://localhost:6006
python Assets/Manatee/MLAgents/Tools/summarize_locomotion.py (Get-ChildItem results/ManatiActividadesMixed01 -Filter 'episodes-*.csv').FullName
```

`summarize_locomotion.py` prints capture rate, capture time and path efficiency by height band and target motion
(`--output file.json` to save). New episode CSVs are written by `MLocomotionMetrics` to
`%USERPROFILE%\AppData\LocalLow\JeffSalas\ProyectoManati\ManateeMetrics` (path shown in its Inspector). The comparison
of all runs is in [RESULTS.md](RESULTS.md).

### Verify

* **Manatee ▸ Verify VR experiment**: plays scene 03 and checks grabbing, lettuce, seeds, grazing, rest and breathing.
  Batch mode (Unity closed):
  `& "C:\Program Files\Unity\Hub\Editor\6000.3.16f1\Editor\Unity.exe" -batchmode -projectPath . -executeMethod MVRExperimentVerification.Run -logFile vr-check.log`
* **Manatee ▸ Scene 01 training ▸ Verify joint policy in Play mode**: checks the 76/8 contract of scene 01.

### Troubleshooting

| Message / symptom | Fix |
| --- | --- |
| `Configure ManateeLocomotionAudioVisual with 8 continuous actions` | Behavior Parameters: name, 76 observations, 8 continuous actions. |
| `Expected three ray sensors…` / `Ray Layer Mask … must match Spawn Obstacle Layers` | Keep the three ray sensors and use the same layer mask as the agent. |
| `Assign a TrainingTarget that is outside the manatee hierarchy.` | Move the target out of `ManateeRealistic`. |
| The trainer waits forever | Press Play in scene 01 after the trainer prints *Start training by pressing the Play button*. |
| ONNX/model shape errors | The model must match 76 observations + 3×21 ray values and 8 actions. |
| Missing references after moving folders by hand | Always move an asset together with its `.meta` (or use `Reorganize-Project.ps1`). |

---

## Español

### Qué es el proyecto y qué se hizo

Una experiencia de VR en Unity 6 para Meta Quest con un manatí controlado por IA. Una sola política de ML-Agents,
**Manatee Activities Mixed 01**, controla el nado, la evasión de obstáculos, la mirada y la atención a sonidos; reglas
en C# controlan comer, pastar, descansar y respirar. El visitante puede ofrecer lechuga y sembrar zacate.

En la limpieza de diciembre de 2026:

* Se revisaron todos los scripts, se documentaron en inglés (XML `/// <summary>` en clases, campos y métodos) y se
  tradujo el texto en español que quedaba (mensajes, tooltips, comentarios). Los objetos de las escenas y los assets
  de arte se renombraron al inglés.
* El código que ninguna escena usa se movió a `Archive/` (fuera de `Assets/`): los agentes separados antiguos
  (`MLocomotionAgent`, `MHeadAttentionAgent`, `MProximityAttentionAgent`), el comparador, el prototipo de VR de lanzar
  la pelota, los generadores de escenas de un solo uso y sus verificadores. Se quitaron sus ramas muertas de los scripts
  activos (por ejemplo el modo de "política de cabeza separada" y el `Scan/Track` de un solo objetivo). **El
  comportamiento de las tres escenas no cambia.**
* Los scripts se reagruparon en `Activities/`, `Training/`, `AI/Agents/`, `AI/Perception/`, `Locomotion/`, `VR/`,
  `Showcase/` y `VisualControllers/`.
* Las tres copias idénticas del modelo desplegado quedaron en **un solo archivo**,
  `Assets/Manatee/MLAgents/Models/ManateeActivitiesMixed01.onnx`, usado por las escenas 01, 02 y 03.
* Las configuraciones de entrenamiento se renombraron en orden (`0_…` a `4_…`); las viejas, los modelos viejos y las
  notas fueron a `Archive/`. **`results/` no se modificó.**

> Si las carpetas siguen con la organización vieja, cierra Unity y ejecuta una vez `Reorganize-Project.ps1` (README.md, paso 0).

### Abrir el proyecto

1. Unity Hub ▸ *Add project from disk* ▸ carpeta `ProyectoManati` ▸ abrir con **Unity 6000.3.16f1**.
2. Espera a que termine la importación y la compilación. La consola no debe mostrar errores rojos.

### Escenas

| Escena | Para qué sirve | Modelo |
| --- | --- | --- |
| `03_ManateeVR` | La experiencia de VR (la única escena del build) | ManateeActivitiesMixed01, Inference Only |
| `02_LocomotionTesting` | Exhibición en escritorio en dos lagunas, sin visor | ManateeActivitiesMixed01, Inference Only |
| `01_LocomotionTraining` | Entrenar o revisar el rig y las arenas | ManateeActivitiesMixed01 como respaldo sin entrenador |

### Jugar la experiencia de VR (03_ManateeVR)

1. Instala la app: `adb install -r Builds/ManateeVR.apk` (o compílala, README.md paso 9) y abre **ProyectoManati**
   desde *Orígenes desconocidos*.
2. Empiezas bajo el agua mirando la zona de nado. Te mueves con el **joystick izquierdo**, giras con el **derecho** y
   agarras con el botón **grip**.
3. **Lechuga** – toma una lechuga de la canasta de la izquierda. El manatí se acerca a tu mano; suéltala o lánzala al
   agua. La sigue, la sujeta con las dos aletas y se la come. La canasta se repone 18 s después.
4. **Zacate** – toma la bolsa de semillas de la derecha, pon la boca sobre una de las tres parcelas vacías (a no más de
   2,6 m) e inclínala hacia abajo, o presiona el gatillo. El zacate crece en unos 5 s; el manatí nada hasta la parcela,
   se apoya en las aletas y pasta (unos 10 s de pastoreo vacían una parcela).
5. **Comportamiento libre** – si lo dejas solo, patrulla, te mira de vez en cuando, descansa (15–20 s) y sube a respirar
   cada 40–60 s (si está comiendo, la respiración puede esperar).

### Probar en el editor sin visor

* En la escena 03 activa el objeto `XR Device Simulator` (hijo de `XR origin and simulator`) para moverte con teclado y
  ratón, y pulsa Play.
* Menús contextuales (⋮ del componente, en Play): `MVRManateeExperiment` ▸ **Test breathing now**;
  `MVRSeedPlot` ▸ **Test planting**; `MBreathVisual` ▸ **Take a breath**.
* Escena 02: selecciona `Lagoon scenarios` ▸ **Show clear lagoon** / **Show green lagoon**. En Play su Inspector muestra
  los botones **Automatic, Rest, Graze, Breathe**.
* Manejo manual: desactiva `MObstacleAvoidanceAgent`, activa `MManualDriver` y mueve sus controles, o marca
  *pirouette once*, *rest belly up*, *rest pose* o *eat lettuce once*.

### Entrenar

Instrucciones completas en README.md, paso 6. En resumen: activa el entorno de Python, ejecuta desde la raíz
`python Assets/Manatee/MLAgents/Tools/train_manatee.py <config.yaml> --run-id=<id-nuevo>` y pulsa Play en la escena 01
con la arena que indica la configuración. Los resultados quedan en `results/<id-nuevo>/`.

### Leer los resultados

```powershell
conda activate manatee-ml
tensorboard --logdir results                       # curvas de todos los entrenamientos, http://localhost:6006
python Assets/Manatee/MLAgents/Tools/summarize_locomotion.py (Get-ChildItem results/ManatiActividadesMixed01 -Filter 'episodes-*.csv').FullName
```

`summarize_locomotion.py` muestra tasa de captura, tiempo de captura y eficiencia por franja de altura y tipo de
objetivo (`--output archivo.json` para guardar). Los CSV nuevos los escribe `MLocomotionMetrics` en
`%USERPROFILE%\AppData\LocalLow\JeffSalas\ProyectoManati\ManateeMetrics`. La comparación de todos los entrenamientos
está en [RESULTS.md](RESULTS.md).

### Verificar

* **Manatee ▸ Verify VR experiment**: reproduce la escena 03 y prueba agarrar, lechuga, semillas, pastoreo, descanso y
  respiración. En modo batch (Unity cerrado): ver el comando en la sección en inglés (`-executeMethod MVRExperimentVerification.Run`).
* **Manatee ▸ Scene 01 training ▸ Verify joint policy in Play mode**: revisa el contrato 76/8 de la escena 01.

### Problemas frecuentes

| Mensaje / síntoma | Solución |
| --- | --- |
| `Configure ManateeLocomotionAudioVisual with 8 continuous actions` | Behavior Parameters: nombre, 76 observaciones y 8 acciones continuas. |
| `Expected three ray sensors…` / `Ray Layer Mask … must match…` | Deja los tres sensores de rayos con la misma máscara que el agente. |
| `Assign a TrainingTarget that is outside the manatee hierarchy.` | Saca el objetivo de `ManateeRealistic`. |
| El entrenador espera sin avanzar | Pulsa Play en la escena 01 cuando diga *Start training by pressing the Play button*. |
| Errores de forma del modelo ONNX | El modelo debe ser de 76 observaciones + 3×21 de rayos y 8 acciones. |
| Referencias perdidas tras mover carpetas a mano | Mueve siempre el asset junto con su `.meta` (o usa `Reorganize-Project.ps1`). |
