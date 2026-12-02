# ProyectoManati — Training results

[English](#english) · [Español](#español) · [Build guide](README.md) · [User guide](README_USAGE.md)

All numbers below come from the archived runs in `results/` (nothing was retrained or deleted for this report):
`run_logs/training_status.json` (final checkpoint reward), the TensorBoard event files (`Manatee/Success` and the
activity series) and the per-episode CSVs written by `MLocomotionMetrics`.

---

## English

### 1. The model in use: Manatee Activities Mixed 01

| | |
| --- | --- |
| Run | `results/ManatiActividadesMixed01` (behavior `ManateeLocomotionAudioVisual`) |
| Deployed file | `Assets/Manatee/MLAgents/Models/ManateeActivitiesMixed01.onnx` (formerly `ManatiMixedShowcase.onnx`, same GUID) |
| SHA-256 | `1AEDDA7FE30378513C94555D60AA1763E04F46DC56F54C13EE5B6D83729F3DF8` — identical to `results/ManatiActividadesMixed01/ManateeLocomotionAudioVisual.onnx` (final checkpoint 1,000,188 steps) |
| Used by | `03_ManateeVR` (the app), both lagoons of `02_LocomotionTesting`, and `01_LocomotionTraining` as fallback without a trainer. Inference Only, deterministic. |
| Network | PPO, 3 hidden layers × 256 units, γ = 0.997, learning rate 7.5e-5 (linear), batch 512, buffer 8192, 1,000,000 steps, seed 187 |
| Inputs | 76 vector values + 3 ray sensors × 21 values |
| Outputs | 8 continuous actions (5 locomotion, 2 head, 1 auditory attention) |

**Yes, it is the model the project uses**, and it is verified byte for byte: before this cleanup the same file
existed three times in `Assets/` (VR/showcase copy, training-scene copy) and once in `results/`; all four had the
SHA-256 above. They are now a single asset.

### 2. How we got here (lineage)

```
manatee-progressive-01  (25 obs, 5 act, 0.3M)        first locomotion curriculum  ──┐ discarded
manatee-height-pursuit-01 (28 obs, 5 act, 2M)        heights + moving targets      ──┘ (no obstacles)
ManateeAvoidanceMix     (28 obs + rays, 5 act, 1M)   first obstacle policy, from scratch  → marked "Malo" (bad)
        │ initialize-from
DescensoMarcha01        (28 obs + rays, 5 act, 4M)   descent & gait curriculum: Locomotion → +Rocks → +Obstacles → +Mixed
        │ 1M "Locomotion solo" checkpoint → prepare_locomotion_seed.py (28/5 → 76/8, first 5 actions preserved)
DescensoMarcha01_SemillaActividades (seed)  →  ManatiActividadesRevisado01 (not archived)
        │
ManatiActividadesSuave01 → Rocks01 → Obstacle01 → Mixed01      (76 obs + rays, 8 act, 1M each)
                                                    ▲ deployed
```

### 3. Why the observations grew (25 → 28 → 76)

An observation is one number the network receives every decision (every 5 physics steps = 0.1 s).

| Contract | Vector values | Ray sensors | Actions | What was added and why |
| --- | ---: | --- | ---: | --- |
| Progressive locomotion | 25 | — | 5 | Goal direction (3) and distance (1), body velocity (3), yaw rate (1), smoothed motor command (5), tail state (5), flipper state (7). Enough to swim to a still target. |
| Height and pursuit | **28** | — | 5 | **+3: target velocity relative to the body.** Moving targets cannot be caught by aiming at where they are; the policy needs to know where they are going. |
| Avoidance and Descent | 28 | **3 × 21** | 5 | **Three ray sensors** (low, middle, high; 7 rays each). They tell the body whether to pass under, over or around rocks, logs and walls. They are separate sensors, so the vector stays at 28. |
| Activities (Suave → Mixed) | **76** | 3 × 21 | **8** | **+36 vision:** up to 8 visible interest points (presence, priority, yaw, pitch) + head angles and velocity, so the manatee can look at food, sprouts and the visitor. **+12 hearing:** presence, direction (3), loudness, relevance, remaining time, distance, attention level, event age, confirmation, visibility of the simulated sound. **+3 actions:** head yaw, head pitch and auditory attention. |

The bigger input lets **one network** swim, avoid, look and listen with the same decision. The price is a harder
learning problem, which is why the activities stages were initialized from the trained swimmer (seed) instead of
starting from zero.

### 4. Comparison of every run

Success = captured / completed episodes. "TB success" = mean of the last 10 points of `Manatee/Success`.
"CSV (last 500)" = the last 500 completed episodes of the run's CSV. Contacts = obstacle contacts per episode.

| Run | Contract | Steps | Final reward | TB success | CSV capture (all) | CSV capture (last 500) | Capture time (s) | Contacts | Abrupt actions | Mean speed (m/s) |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| manatee-progressive-01 | 25/5 | 304,958 | 0.027 | 21.4 % | — | — | — | — | — | — |
| manatee-height-pursuit-01 (2nd session) | 28/5 | 2,000,016 | 2.326 | 100 % | 99.9 % | 99.8 % | 22.4 | 0.02 | 5.2 | 1.12 |
| ManateeAvoidanceMix | 28/5 + rays | 1,000,051 | 0.266 | 60.7 % | 85.7 %* | 84.8 % | 35.6 | 0.13 | 0.2 | 0.91 |
| Descent · Locomotion | 28/5 + rays | 1,000,178 | 2.611 | 96.0 % | 85.2 % | 95.8 % | 25.6 | 0.00 | 6.9 | 1.03 |
| Descent · +Rocks | 28/5 + rays | 2,000,057 | 1.428 | 93.6 % | 87.9 % | 95.4 % | 28.3 | 0.30 | 4.0 | 1.09 |
| Descent · +Obstacles | 28/5 + rays | 3,000,211 | 1.697 | 93.7 % | 95.1 % | 94.0 % | 27.3 | 0.26 | 4.5 | 1.04 |
| Descent · +Mixed | 28/5 + rays | 4,000,033 | 1.368 | 78.3 % | 82.7 % | 80.0 % | 28.2 | 0.30 | 2.9 | 1.00 |
| Activities · Suave (Smooth) | 76/8 + rays | 1,000,096 | −0.348 | 83.7 % | 78.7 % | 80.0 % | 41.9 | 0.00 | 4.9 | 0.57 |
| Activities · Rocks | 76/8 + rays | 1,000,181 | −1.161 | 71.3 % | 75.2 % | 79.6 % | 43.0 | 0.29 | 5.5 | 0.57 |
| Activities · Obstacle | 76/8 + rays | 1,000,248 | −1.027 | 71.2 % | 69.9 % | 72.6 % | 42.4 | 0.34 | 5.4 | 0.55 |
| **Activities · Mixed** | **76/8 + rays** | **1,000,188** | **−1.512** | **60.7 %** | **60.7 %** | **62.2 %** | **44.4** | **0.35** | **4.2** | **0.54** |

\* AvoidanceMix wrote four CSVs (one per parallel session); the other three captured only 46 %, 31 % and 36 %.

Activity metrics of the four joint stages (TensorBoard, mean over the run):

| Metric | Suave | Rocks | Obstacle | **Mixed** |
| --- | ---: | ---: | ---: | ---: |
| Lettuce captured | 0.86 | 0.94 | 0.74 | **0.77** |
| Grazing patch captured | 0.44 | 0.34 | 0.47 | **0.29** |
| Breathing cycle completed | 1.00 | 0.99 | 1.00 | **1.00** |
| Target captured after breathing | 0.91 | 0.86 | 0.78 | **0.64** |
| Fixed point of interest captured | 1.00 | 0.99 | 1.00 | **0.99** |
| Gaze within fixation tolerance | 0.10 | 0.14 | 0.18 | **0.22** (best) |
| Clean capture past a low obstacle | — | 0.13 | 0.36 | **0.36** |
| Clean capture past a high obstacle | — | — | 0.29 | **0.24** |

### 5. Why the other runs were discarded

* **manatee-progressive-01** – first curriculum; it was stopped at 0.3 M of the planned 1 M steps with only
  ~21 % success. Its 25-value input cannot represent moving targets.
* **manatee-height-pursuit-01** – excellent in open water (≈100 %), but it never saw an obstacle and has no
  vision or hearing. It proved the 28-value pursuit contract that every later model kept.
* **ManateeAvoidanceMix** – first obstacle policy, trained from scratch on mixed obstacles. Its reward collapsed from
  1.07 (900 k) to 0.27 at the end, three of its four sessions captured fewer than half of the targets, and the folder
  was marked `Malo.txt` ("bad"). It was kept only as the starting point of the Descent run.
* **Descent (DescensoMarcha01)** – a good obstacle swimmer (94–96 % on Locomotion/Rocks/Obstacles, 78–83 % on Mixed),
  but it only has **5 locomotion outputs**. The VR experience needs head and attention outputs (8 actions), so this
  network cannot drive scenes 02 and 03. Its 1 M checkpoint became the **seed** of the joint policy.
* **Activities Suave, Rocks, Obstacle** – the same 76/8 policy at earlier points of the curriculum. Each one was
  trained and measured only on its own arena (Suave/Locomotion without obstacles, then rocks, then walls/logs), so
  each is the starting point of the next stage rather than an alternative.

### 6. Why Mixed 01 is the right model for the application

1. **It is the only kind of network that can run the experience.** Scenes 02 and 03 need 76 inputs and 8 outputs
   (swim + head + attention). Only the four activities models have that contract, and Mixed is the final one.
2. **It was trained where the experience happens.** The Mixed arena combines open water, low rocks, walls and logs.
   Suave, Rocks and Obstacle never trained on that combination, so their higher capture rates come from easier arenas.
3. **It is the best on the qualities a visitor sees:** the highest gaze fixation (0.22, twice Suave), the fewest
   abrupt actions of the four joint stages (4.2 per episode), clean captures past low obstacles as good as Obstacle,
   the breathing cycle completed every time, and calm, manatee-like swimming (≈0.54 m/s instead of ≈1.1 m/s for the
   swim-only policies, thanks to the costs on high tail effort, sharp turns and steering reversals).
4. It keeps everything learned before: each stage was initialized from the previous one.

**What it is not best at, honestly:** its raw capture rate (61 %) is the lowest in the table, grazing captures
(0.29) and captures after breathing (0.64) dropped compared with earlier stages, and its final checkpoint reward
(−1.51) is lower than the intermediate 989,914 checkpoint (−0.79). Negative rewards are expected in these stages:
capture is worth 1.25, but every episode pays time, travel, turning and tail-effort costs. None of these numbers is a
head-to-head comparison, because every run was measured on a different arena and task mix. In the application the
manatee never "fails": a missed target simply continues the patrol, and the rule-based activities take over at the
food, the grass and the surface.

To compare checkpoints fairly in the future: evaluate every ONNX in the **same** arena (Mixed), with the same seed and
task mix, Inference Only, and summarize the CSVs with `summarize_locomotion.py`.

### 7. Reproduce these numbers

```powershell
Get-FileHash -Algorithm SHA256 Assets/Manatee/MLAgents/Models/ManateeActivitiesMixed01.onnx, results/ManatiActividadesMixed01/ManateeLocomotionAudioVisual.onnx
python Assets/Manatee/MLAgents/Tools/summarize_locomotion.py (Get-ChildItem results -Recurse -Filter 'episodes-*.csv').FullName --output summary.json
tensorboard --logdir results
```

---

## Español

### 1. El modelo en uso: Manatee Activities Mixed 01

| | |
| --- | --- |
| Entrenamiento | `results/ManatiActividadesMixed01` (comportamiento `ManateeLocomotionAudioVisual`) |
| Archivo desplegado | `Assets/Manatee/MLAgents/Models/ManateeActivitiesMixed01.onnx` (antes `ManatiMixedShowcase.onnx`, mismo GUID) |
| SHA-256 | `1AEDDA7FE30378513C94555D60AA1763E04F46DC56F54C13EE5B6D83729F3DF8`, idéntico al ONNX final de la corrida (1.000.188 pasos) |
| Lo usan | `03_ManateeVR` (la app), las dos lagunas de `02_LocomotionTesting` y `01_LocomotionTraining` como respaldo sin entrenador. Inference Only, determinista. |
| Red | PPO, 3 capas ocultas × 256 neuronas, γ = 0,997, tasa de aprendizaje 7,5e-5, lote 512, búfer 8192, 1.000.000 pasos, semilla 187 |
| Entradas / salidas | 76 valores + 3 sensores de rayos × 21 / 8 acciones continuas (5 de nado, 2 de cabeza, 1 de atención auditiva) |

**Sí, es el modelo que usa el proyecto**, verificado byte a byte: antes de la limpieza el mismo archivo estaba tres
veces en `Assets/` y una en `results/`, todos con el SHA-256 de arriba. Ahora es un solo asset.

### 2. Cómo se llegó a él

Progressive (25 obs) → Height & pursuit (28 obs, objetivos móviles) → AvoidanceMix (primer modelo con obstáculos,
marcado "Malo") → **Descenso** (currículo de 4 M pasos: Locomotion → +Rocks → +Obstacles → +Mixed) → su checkpoint de
1 M ("Locomotion solo") se convirtió con `prepare_locomotion_seed.py` en la **semilla** 76/8 → `ManatiActividadesRevisado01`
(no archivado) → **Suave → Rocks → Obstacle → Mixed** (1 M pasos cada una, cada etapa inicializada con la anterior).
El diagrama está en la sección 2 en inglés.

### 3. Por qué subieron las observaciones (25 → 28 → 76)

Una observación es un número que la red recibe en cada decisión (cada 5 pasos de física = 0,1 s).

* **25** (Progressive): dirección (3) y distancia (1) al objetivo, velocidad del cuerpo (3), giro (1), comando suavizado
  del motor (5), estado de la cola (5) y de las aletas (7). Suficiente para nadar hacia un objetivo quieto.
* **28** (Height & pursuit): **+3 de velocidad del objetivo relativa al cuerpo**. Para atrapar un objetivo que se mueve
  hay que saber hacia dónde va, no solo dónde está.
* **28 + 3 sensores de rayos** (Avoidance y Descenso): rayos bajos, medios y altos (7 rayos, 21 valores cada uno) para
  decidir si pasar por debajo, por encima o alrededor de rocas, troncos y paredes. Son sensores aparte; el vector sigue en 28.
* **76** (Actividades): **+36 de visión** (hasta 8 puntos de interés visibles con presencia, prioridad, ángulo
  horizontal y vertical, más ángulos y velocidad de la cabeza) para mirar la comida, los brotes y al visitante;
  **+12 de audición** (presencia, dirección, volumen, relevancia, tiempo restante, distancia, nivel de atención, edad
  del evento, confirmación y visibilidad del sonido simulado); y **+3 acciones** (giro y cabeceo de la cabeza, atención
  auditiva).

Con más entradas **una sola red** nada, esquiva, mira y escucha en la misma decisión. El costo es un problema más
difícil de aprender; por eso las etapas de actividades empezaron desde el nadador ya entrenado (la semilla).

### 4. Comparación de todos los entrenamientos

La tabla completa (pasos, recompensa final, éxito en TensorBoard, captura en CSV, tiempo de captura, contactos,
acciones bruscas y velocidad) y la tabla de métricas de actividades están en la sección 4 en inglés; los números son
los mismos. Resumen:

| Entrenamiento | Contrato | Éxito TensorBoard | Captura CSV (últimos 500) | Contactos | Velocidad media |
| --- | --- | ---: | ---: | ---: | ---: |
| Progressive | 25/5 | 21,4 % | — | — | — |
| Height & pursuit | 28/5 | 100 % | 99,8 % | 0,02 | 1,12 m/s |
| AvoidanceMix | 28/5 + rayos | 60,7 % | 84,8 % (otras sesiones 31–46 %) | 0,13 | 0,91 m/s |
| Descenso (Locomotion / +Rocks / +Obstacles / +Mixed) | 28/5 + rayos | 96 / 94 / 94 / 78 % | 96 / 95 / 94 / 80 % | 0,00–0,30 | ≈1,0 m/s |
| Actividades Suave / Rocks / Obstacle | 76/8 + rayos | 84 / 71 / 71 % | 80 / 80 / 73 % | 0,00 / 0,29 / 0,34 | ≈0,56 m/s |
| **Actividades Mixed (en uso)** | **76/8 + rayos** | **60,7 %** | **62,2 %** | **0,35** | **0,54 m/s** |

### 5. Por qué se descartaron los demás

* **Progressive**: se detuvo a 0,3 M de los 1 M pasos previstos con solo ~21 % de éxito; con 25 entradas no
  puede seguir objetivos móviles.
* **Height & pursuit**: excelente en aguas abiertas (≈100 %), pero nunca vio un obstáculo y no tiene visión ni audición.
  Sí dejó el contrato de 28 valores que conservaron todos los modelos posteriores.
* **AvoidanceMix**: primer modelo con obstáculos, entrenado desde cero; su recompensa cayó de 1,07 (900 k) a 0,27 al
  final, tres de sus cuatro sesiones capturaron menos de la mitad y la carpeta quedó marcada con `Malo.txt`. Solo se usó
  como punto de partida del Descenso.
* **Descenso**: buen nadador con obstáculos (94–96 %, 78–83 % en Mixed), pero solo tiene **5 salidas de nado**. La
  experiencia de VR necesita también la cabeza y la atención (8 acciones), así que no puede manejar las escenas 02 y 03.
  Su checkpoint de 1 M se convirtió en la **semilla** del modelo conjunto.
* **Suave, Rocks y Obstacle**: la misma red 76/8 en etapas anteriores del currículo. Cada una se entrenó y midió solo en
  su arena (sin obstáculos, luego rocas, luego paredes/troncos); cada una es el punto de partida de la siguiente, no una
  alternativa.

### 6. Por qué Mixed 01 es el modelo correcto para la aplicación

1. **Es el único tipo de red que puede correr la experiencia**: las escenas 02 y 03 necesitan 76 entradas y 8 salidas,
   y Mixed es el último de los cuatro modelos con ese contrato.
2. **Se entrenó donde ocurre la experiencia**: la arena Mixed combina agua abierta, rocas bajas, paredes y troncos. Las
   tasas más altas de Suave, Rocks y Obstacle vienen de arenas más fáciles.
3. **Es el mejor en lo que ve el visitante**: la mejor fijación de la mirada (0,22, el doble que Suave), la menor
   cantidad de acciones bruscas de las cuatro etapas conjuntas (4,2 por episodio), capturas limpias tras obstáculos bajos
   iguales a Obstacle, el ciclo de respiración completado siempre y un nado tranquilo, propio de un manatí (≈0,54 m/s
   frente a ≈1,1 m/s de los modelos solo de nado, gracias a los costos por esfuerzo alto de la cola, giros bruscos y
   cambios de dirección).
4. Conserva todo lo aprendido antes: cada etapa se inicializó con la anterior.

**Dónde no es el mejor, con honestidad**: su tasa de captura bruta (61 %) es la más baja de la tabla, las capturas de
pastoreo (0,29) y tras respirar (0,64) bajaron frente a etapas anteriores, y la recompensa de su checkpoint final
(−1,51) es menor que la del checkpoint intermedio 989.914 (−0,79). Las recompensas negativas son normales en estas
etapas: capturar vale 1,25, pero cada episodio paga tiempo, recorrido, giros y esfuerzo de la cola. Ninguna de estas
cifras es una comparación directa, porque cada corrida se midió en otra arena y con otra mezcla de tareas. En la
aplicación el manatí nunca "falla": si no alcanza un objetivo sigue patrullando, y las actividades por reglas toman el
control en la comida, el zacate y la superficie.

Para comparar checkpoints de forma justa en el futuro: evalúa cada ONNX en la **misma** arena (Mixed), con la misma
semilla y mezcla de tareas, en Inference Only, y resume los CSV con `summarize_locomotion.py`.

### 7. Reproducir estos números

Ver los comandos de la sección 7 en inglés (`Get-FileHash`, `summarize_locomotion.py` y `tensorboard --logdir results`).
