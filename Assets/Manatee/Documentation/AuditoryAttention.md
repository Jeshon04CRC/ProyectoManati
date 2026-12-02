# Entrenamiento conjunto: locomoción, visión y audición — escena 1

La escena `01_LocomotionTraining.unity` usa **un solo Agent por manatí**, `MObstacleAvoidanceAgent`, y un solo comportamiento: **ManateeLocomotionAudioVisual**. El modelo aprende desde cero toda la locomoción, evasión, atención visual y respuesta auditiva. Ya no hay una política auditiva hija ni un modelo de locomoción congelado. Los ONNX antiguos permanecen en disco para sus otros usos, pero no se asignan a la política conjunta.

## Contrato del modelo

- 76 observaciones vectoriales: 28 de locomoción/target, 36 de candidatos visuales y estado del cuello, y 12 de audición. Se conservan además los tres sensores de rayos de evasión.
- Las 12 auditivas son presencia, dirección local XYZ, intensidad percibida, relevancia simulada, duración restante, distancia normalizada, nivel de atención, edad del evento, confirmación ya recompensada y visibilidad actual.
- 8 acciones continuas: esfuerzo, cadencia, giro corporal, ascenso/descenso, asistencia de aletas, velocidad yaw de cabeza, velocidad pitch de cabeza y atención auditiva. La atención usa el tramo positivo [0,1] de su acción; valores negativos significan ignorar.
- Un único episodio, flujo de decisiones y recompensa. El controlador auditivo es un MonoBehaviour auxiliar, sin red, Agent ni DecisionRequester propios.

`MAuditoryTrainingSetup`, en el objeto raíz **Auditory training - scene 01**, conecta el sensor/controlador al entrar en Play y asigna **Joint Model** a los agentes. El archivo de escena ya guarda los cuatro Behavior Parameters con 76/8, nombre conjunto, Default y Model vacío. Los menús antiguos de modalidad quedan deshabilitados en esta escena para evitar configuraciones incompatibles.

## Percepción y movimiento

`MAuditoryEmitter` simula eventos con posición, radio, intensidad, relevancia y duración. `MAuditorySensor` escucha en todas las direcciones y alturas, con atenuación por distancia; no usa rayos auditivos ni procesa audio real. Si coinciden varios eventos, observa el más intenso. Los Gizmos muestran el radio y la fuente detectada.

Los emisores alternan posiciones frontales, traseras, laterales, superiores e inferiores, distancias de 2–6 m, sonidos de 5 s y silencios de 3 s. Un 30% de eventos son irrelevantes, independientemente de su dirección. Los emisores pueden quedar ocultos por geometría; la confirmación visual sigue dependiendo del FOV y los raycasts existentes.

La política decide el giro del cuerpo directamente, sin suma de órdenes de otra red. El motor mantiene su filtrado físico y la cabeza sus límites anatómicos y suavizado. Una recompensa auxiliar favorece orientar primero el cuello antes de inspeccionar con el cuerpo, sin bloquear giros necesarios para navegar. Esta secuencia debe aprenderse: no hay un giro automático hacia el emisor. La atención caduca y su nivel disminuye suavemente; la política aprende a recuperar la mirada habitual.

Se conservan las recompensas y penalizaciones de locomoción, captura y obstáculos. La audición añade mejora máxima de alineación por evento y una única confirmación visual, con costes por atender sonidos irrelevantes, esfuerzo y cambios bruscos. No recompensa repetir oscilaciones. Su peso inicial es **Auditory Reward Scale = 0.25**. La recompensa de mirada pasa a ser un coste de error ponderado, sin premio constante por permanecer quieto, y pierde peso durante la atención a un sonido relevante.

## Entrenamiento manual desde cero

**No se ha ejecutado entrenamiento.** Con la escena 1 abierta y fuera de Play:

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python Assets/Manatee/MLAgents/Tools/train_manatee.py Assets/Manatee/MLAgents/Configs/ManateeLocomotionAudioVisual.yaml --run-id=ManatiConjunto01
```

Pulse Play cuando aparezca `Listening on port 5004`. El único comportamiento entrenable de esta escena debe ser **ManateeLocomotionAudioVisual**. El YAML adapta la configuración de locomoción a una red 256×3 y un presupuesto de 4 millones de pasos; no garantiza convergencia. Active solo las arenas que quiera usar; su estado de activación se conserva.

Para reanudar ESTE entrenamiento, repita el comando con `--resume`. No use `--resume` ni `--initialize-from` con ejecuciones antiguas de locomoción, mirada o audición separada: sus contratos son incompatibles. No use `train_swim_gaze.py`, que implementa el esquema anterior de pesos reutilizados.

Al finalizar, importe `results/ManatiConjunto01/ManateeLocomotionAudioVisual.onnx` en Assets y asígnelo a **Joint Model** del objeto raíz. No hay que asignar modelos separados de locomoción y audición. Sin modelo y sin entrenador se ejecuta la heurística de locomoción existente y comandos neutros de cabeza/atención: eso no demuestra aprendizaje.

## Verificación

`Manatee > Entrenamiento escena 01 > Verificar politica conjunta en Play` comprueba, sin entrenador, que cada animal tenga un único Agent, Behavior Parameters 76/8, referencias válidas y exactamente 76 observaciones producidas. `MAuditoryVerification.Run` mantiene también comprobaciones de detección en seis direcciones, atenuación, radio y caducidad para ejecución batch aislada.

Después de entrenar deberá medir capturas, colisiones, orientación a sonidos relevantes y recuperación del target. El cambio de contrato exige volver a validar el comportamiento completo. Las escenas 2 y 3 no se configuran para esta política.

Verificación realizada el 20-11-2026: scripts de ejecución y Editor compilados; prueba de integración en Play superada (un Agent, comportamiento conjunto Default, 76 observaciones efectivamente emitidas y 8 acciones). Sin entrenador conectado y sin entrenamiento. Esta prueba no mide aprendizaje ni convergencia.
