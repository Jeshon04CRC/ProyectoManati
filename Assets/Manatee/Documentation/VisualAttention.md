# Atención visual del manatí

> Actualización 20-11-2026: la escena 1 usa ahora una sola política de locomoción, visión y audición. Consulte [AuditoryAttention.md](AuditoryAttention.md) para el contrato 76/8 y el comando vigente. Las instrucciones de entrenamiento de escena 1 que siguen describen la configuración anterior.

## Escena 1. Atención aprendida (configuración anterior)

Abra **01_LocomotionTraining** y pulse **Play**. Cada una de las cuatro arenas tiene un solo agente en **ManateeRealistic → PhysicsRoot**. El comportamiento **ManateeLearnedAttention** usa los tres sensores de evasión originales y un vector de 64 números. Los primeros 28 describen el nado hacia el Target. A continuación hay ocho grupos de cuatro números (presencia, prioridad y dos ángulos alcanzables) y cuatro números del estado del cuello (ángulos y velocidades). Los huecos sin detección llegan a cero. Si hay más de ocho objetos visibles se observan los ocho más cercanos. La admisión depende de la geometría del sensor. La escala de prioridad es continua y conserva el orden de los enteros.

El ONNX aprende a puntuar todas las detecciones y la opción de reposo. Examina la prioridad, la presencia y la diferencia respecto a la orientación actual. Sus pesos de atención combinan los datos visuales y alimentan el control aprendido del cuello. Si enciende Unity sin entrenador, el sensor proporciona detecciones sin seleccionar ningún punto. La política produce esfuerzo, cadencia, giro, ascenso y asistencia de aletas en las salidas 0–4 y velocidades de yaw y pitch en 5–6. El cuello mantiene sus límites físicos. El motor conserva los pesos de evasión ya aprendidos y persigue el mismo TrainingTarget cuando aparece un estímulo.

### Cómo se entrena

El lanzador inicializa los pesos de nado y orientación de cabeza a partir de los ONNX disponibles. Entrena la elección mediante un problema de recompensa de un paso con conjuntos aleatorios de observaciones, posiciones de entrada permutadas y una opción de reposo. Otorga recompensa por elegir un objeto visible de prioridad máxima, por mantener la dirección más próxima en empates y por elegir reposo si no hay objetos. Después PPO ajusta la atención y las acciones de cabeza con el movimiento del animal y la oclusión física en Unity. La referencia de máxima prioridad en C# se calcula únicamente cuando hay entrenador, para puntuar la mirada. La política ejecutada por el jugador calcula la elección con los pesos del ONNX.

Con la escena 1 abierta y Unity fuera de Play, desde **Anaconda Prompt**:

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python Assets/Manatee/MLAgents/Tools/train_swim_gaze.py Assets/Manatee/MLAgents/Configs/ManateeSwimAndGaze.yaml --run-id=MiradaAprendida02
```

Pulse **Play** cuando aparezca `Listening on port 5004`. El entrenador anunciará `ManateeLearnedAttention?team=0`. Una ejecución nueva comienza por entrenar los pesos de selección. Para partir del checkpoint entregado añada `--initialize-from=MiradaAprendida01`. Para reanudar su ejecución interrumpida utilice su mismo identificador y `--resume`. El YAML conserva el presupuesto de 100 000 pasos. Los checkpoints anteriores de 35 observaciones tienen otra forma de entrada. El resultado nuevo se guarda en `results/MiradaAprendida02/ManateeLearnedAttention.onnx`. Asígnelo al **Model** de cada **PhysicsRoot** o sustituya el ONNX de atención aprendida conservando su archivo .meta.

### Prueba de la conducta

**Manatee → Visual attention → Verify swimming past an interest in scene 1** mide el eje real de los ojos frente a dos objetos colocados a izquierda y derecha. Comprueba la inversión de prioridades, la oclusión con una pantalla, la desaparición de un estímulo y el retorno al reposo al retirar ambos. Luego libera el cuerpo y verifica que el manatí mira un objeto lateral, lo rebasa y toca el TrainingTarget. Las pruebas usan inferencia determinista sin entrenador.

La ejecución entregada, `MiradaAprendida01`, completó las seis etapas en la arena activa **Locomotion**, con semilla 187 y escala temporal 60. El modelo final corresponde al paso 100 050. La escena también tiene el modelo asignado en Rocks, Mixed y Obstacle, desactivadas en el archivo guardado.

| Prueba en Unity sin entrenador | Error del eje de los ojos después de 2,8 s |
| --- | ---: |
| Dos objetos, prioridad mayor a la izquierda | 0,67° |
| Inversión de prioridades hacia la derecha | 0,95° |
| Una pantalla oculta el objeto prioritario y queda visible el izquierdo | 0,53° |
| Desaparece el izquierdo y queda visible el derecho | 0,30° |
| Ambos desaparecen y la cabeza vuelve al reposo | 0,13° |

En la prueba de nado libre, el manatí miró el estímulo lateral, lo rebasó y tocó el TrainingTarget después de reducir en 7,03 m la distancia inicial entre centros. En una prueba adicional del ONNX con 128 pares aleatorios y posiciones de entrada permutadas, la mirada terminó dentro de 2° en las cuatro condiciones ensayadas. Las cinco salidas del motor coincidieron con las del ONNX original para las mismas entradas de locomoción.

Estas pruebas miden la fijación tras un intervalo estable. El último resumen de PPO (paso 98 304) incluye también apariciones, desplazamientos y cambios de foco. En esa ventana el error medio alcanzable fue de 2,98°, la fijación quedó dentro de 2° en el 56,45 % de las muestras visibles y la primera fijación completada tardó una media de 0,43 s. La validación en Unity se hizo en Play sin visor.

## Resultado de la validación de la escena 4

La escena incluye el ONNX entrenado hasta el paso 150 056, con Unity 6000.3.16f1, ML-Agents 4.1.0 y el entrenador Python 1.1.0. Se verificaron los archivos de la escena, los scripts y el modelo contra la copia utilizada en Play Mode. Pasaron 26 comprobaciones en los seis escenarios, incluidas oclusión desde dentro de una pared, autooclusión, pérdida y recuperación del collider, ausencia de un controlador Animator competidor y movimiento de Bone.005.

| Prueba en Play Mode | Resultado |
| --- | --- |
| Cinco direcciones visibles reservadas, con una de ellas fuera del alcance anatómico | Error medio alcanzable de 0,62° frente a 10,11° manteniendo la cabeza recta. El 98,6 % de las muestras quedó dentro de 2°. |
| Dos intervalos sin foco | Error medio respecto al reposo de 0,59°. |
| Seis targets estáticos a 4–6 m, con repeticiones de la misma pose, orientación y semilla | Con atención, 6 de 6 capturas y media de 4,93 s. Sin atención, 6 de 6 y media de 4,94 s. Los tiempos individuales difirieron en pasos físicos. |

La prueba angular mantiene cada posición 3 s y excluye el primer segundo tras cada cambio. El último resumen de entrenamiento, que sí incluye transiciones, registró 2,38° de error alcanzable, 73,1 % de las muestras visibles dentro de 2° y cero violaciones anatómicas (paso 149 504). Seis trayectos estáticos permiten detectar regresiones básicas. La equivalencia estadística en recorridos largos o con targets móviles y la calibración visual en visor siguen pendientes.

Los resultados reanudables están en `results/HeadPilot`, incluidos los eventos de TensorBoard, el checkpoint de PyTorch y la configuración ejecutada. Se entrenó primero hasta 32 792 pasos con las seis etapas y después se reanudó hasta 150 056 en la etapa combinada. Ambas sesiones usaron semilla 187, escala temporal 75 y tres episodios mínimos por lección. El YAML para una ejecución nueva usa escala 15 y ocho episodios mínimos. Para continuar los pesos entregados, aumente `max_steps` y ejecute el lanzador con `--run-id=HeadPilot --resume`. La prueba final se ejecutó en batch sin visor. Unity registró una excepción de su índice de búsqueda al arrancar y completó las pruebas con código de salida 0.

## Abrir y probar la escena 4

Abra **Manatee → Visual attention → Open training scene**. La escena `04_VisualAttention` deriva de la de comparación. El nadador activo usa `ManateeLocomotionPursuit_Primero_Mejor` en Inferencia, su Rigidbody, su target y sus reglas de captura. El objeto hijo **Head attention policy** contiene otra política. En Play, seleccione ese objeto y active Gizmos para ver el campo visual y las líneas hacia los puntos registrados. Los rayos verdes llegan al objeto, los rojos terminan en la obstrucción o en un fallo de detección y un círculo amarillo marca el foco seleccionado. Inspeccione el resultado a velocidad normal.

En **MAttentionScenarios**, elija **Stage** de 1 a 6 antes de Play. Cuando entrena con Python, el parámetro `attention_stage` determina la etapa al comenzar cada episodio. Al desactivar el generador se retiran sus estímulos. Los puntos de interés colocados en el mundo siguen funcionando.

| Etapa | Estímulo y resultado esperado |
| --- | --- |
| 1 | Una esfera se presenta alternativamente en direcciones aleatorias. El agente la adquiere y vuelve al reposo durante el intervalo vacío. |
| 2 | A y B están a lados opuestos. A tiene la prioridad mayor. |
| 3 | A desaparece al 40 % de la presentación. B pasa a ser el foco. |
| 4 | Una pantalla intercepta el rayo hacia A durante la primera mitad. El foco cambia de B a A al descubrirla. |
| 5 | Aparecen puntos altos, bajos y laterales, algunos visibles fuera del alcance del cuello. La orientación deseada se satura en el límite. |
| 6 | Cambian posición, prioridad, presencia y oclusión mientras sigue activa la persecución del target. |

## Rig y componentes

El FBX importa **Bone.005** como el cuello que controla la cabeza. El campo `head` de `MGazeVisual` está vacío en el rig utilizado. Los ejes serializados del control visual original son Z local para yaw e Y local para pitch. El torso y el pivote visual tienen movimiento procedural propio. La nueva rama en **MGazeVisual.cs** aplica un desplazamiento sobre las rotaciones locales de reposo y lo reaplica en LateUpdate. Es el único script preexistente modificado. Los scripts de locomoción, recompensa, seguimiento, motor y animación conservan sus propios campos y llamadas.

- **MGazeVisual** conserva el cuello asignado. Si otro rig tiene un hueso de cabeza independiente, debe descender del cuello. Asigne ambos y ajuste `headShare` para repartir el ángulo. Compruebe que ningún clip, restricción, Rigidbody o collider dependa de las articulaciones que se van a girar. El instalador rechaza cadenas físicas.
- **Eye origin** es un hijo del hueso móvil. Su eje Z azul mira hacia delante y su eje Y verde apunta hacia arriba en reposo. Se crea inicialmente en el pivote del cuello. Para una calibración más precisa muévalo al centro entre los ojos. **Neutral gaze frame** es hermano del cuello y sigue al torso. Si corrige la orientación de los ojos en reposo, aplique la misma orientación mundial al marco neutro. El cálculo convierte esa orientación a los ejes importados de cada hueso.
- **MVisualAttentionSensor** usa los ojos reales para el origen y el campo de visión. Los límites iniciales de 100° por 70° y 12 m son parámetros de diseño para el entorno. La adquisición reserva 2° en cada borde y el seguimiento emplea el campo completo. Una oclusión siempre invalida el foco en el siguiente barrido. Se comprueba una vez por decisión, cada 0,1 s en esta escena.
- **MVisualInterest** puede añadirse a objetos existentes o prefabs que aparezcan en ejecución. Asigne un collider habilitado y el punto visual dentro del collider. El collider debe estar en la capa elegida para los puntos. Un `EntityId` identifica cada instancia viva, incluidas las copias de un prefab. Configure `priority`, `available` y `tieOrder`. El foco actual gana un empate. Para una adquisición nueva gana el menor `tieOrder`, seguido del orden de registro. Se puede desactivar el componente, el objeto o solo su disponibilidad.
- **Capas**. La escena usa la capa 2, *Ignore Raycast*, mediante una máscara explícita para los puntos de interés. La pantalla de entrenamiento usa la capa Obstacle (8). Sus colliders son triggers. Los rayos normales con la máscara predeterminada los omiten. Los obstáculos sólidos en Default, Floor, ObstacleLow, ObstacleHigh y Obstacle bloquean la visión. `opaqueTriggerLayers` permite añadir pantallas invisibles a la física de contacto. El volumen de spawn, que también es un trigger en la capa 2, permanece transparente. Para objetos propios, elija su capa en `interestLayers` y las capas opacas en `obstacleLayers`. Un solapamiento pequeño alrededor de los ojos rechaza las detecciones si el origen entra en un obstáculo opaco. El sensor descarta los colliders del propio animal y compara la distancia a la superficie de interés con el primer bloqueador.
- **MHeadAttentionAgent** recibe siete números en este orden, presencia (0/1), yaw y pitch alcanzables del foco, yaw y pitch actuales y dos velocidades angulares. Los ángulos se normalizan por el límite de su lado y las velocidades por la velocidad máxima configurada. La prioridad solo interviene en la selección. La distancia no afecta al giro una vez definida la dirección. Los dos canales continuos son velocidades normalizadas, derecha y arriba positivas. La velocidad facilita controlar el movimiento entre decisiones. El filtro exponencial y el límite de magnitud reducen aceleraciones bruscas. Los límites del rig son inicialmente 12° a cada lado y 6° arriba y abajo, con 25°/s en seguimiento, 16°/s durante el retorno y filtrado de 0,12 s. Compruebe esos valores con el rig y el visor durante la calibración.
- **MAttentionScenarios** presenta tres objetos reutilizados y una pantalla, alrededor de un marco que acompaña al animal. El campo `seed` y el número de episodio alimentan un generador local independiente del azar de locomoción. Los últimos 0,8 s de cada presentación de 4 s están vacíos. Para evaluar generalización, varíe la semilla y coloque puntos fijos en el entorno. La reproducibilidad cubre el calendario y las posiciones relativas de los estímulos.
- Para instalar en otra escena seleccione el objeto con `MGazeVisual` y ejecute **Manatee → Visual attention → Install on selected gaze rig**. Asigne el ONNX de cabeza al Behavior Parameters del hijo y elija **Inference Only**. En este uso se mantiene la atención continua sin episodios artificiales ni generador. Los puntos se pueden añadir o quitar independientemente del Target principal.

## Política y recompensa de la escena 4

| Alternativa | Integración y coste |
| --- | --- |
| Una política de locomoción y atención | Ampliar de cinco a siete acciones y agregar observaciones cambia las dimensiones de entrada y salida. El ONNX actual y el checkpoint de PPO ordinario tienen el contrato anterior. Una red conjunta exigiría entrenamiento y validación de locomoción, o una migración explícita de pesos con congelación o destilación. Podría aprender coordinación conjunta, con mayor riesgo de interferencia y una sola inferencia. |
| Dos políticas, implementada | El nadador conserva sus 28 observaciones y cinco acciones, y los sensores adicionales de las variantes de evasión siguen perteneciendo a esas variantes. El segundo comportamiento se entrena por separado. Hay una inferencia adicional y el selector programado establece qué punto interesa. La cabeza solo escribe los dos ángulos visuales. |

El agente optimiza una recompensa por unidad de tiempo. Recibe una puntuación por mantenerse cerca del ángulo alcanzable y paga costes por error absoluto normalizado, velocidad, aceleración y esfuerzo contra los topes. Cuando desaparece el objetivo, la referencia pasa a cero. El retorno lo aprende la política. Una oscilación vuelve a incurrir en el coste de error durante todo el desplazamiento. La geometría del ojo mide además el error bruto hacia el punto y el error hacia la dirección alcanzable. La primera medida puede permanecer alta para puntos extremos aunque la segunda sea baja.

## Entrenar, exportar y usar la escena 4

Desde Anaconda Prompt, con la escena preparada y el editor fuera de Play:

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python Assets/Manatee/MLAgents/Tools/train_manatee.py Assets/Manatee/MLAgents/Configs/ManateeHeadAttention.yaml --run-id=HeadAttention01
```

Al aparecer el mensaje de escucha del entrenador, pulse Play. El Behavior de cabeza usa **Default**, 7 observaciones, un stack, dos acciones continuas, sin ramas discretas, periodo 5 y repetición de acciones. El Behavior de locomoción sigue en **Inference Only**. Un episodio de cabeza dura 1000 pasos físicos (20 s). Terminarlo reinicia cabeza y estímulos. La captura y el timeout de locomoción siguen su ciclo propio.

El YAML configura PPO con dos capas de 64 unidades para un estado pequeño, buffer de 2048 decisiones y minibatch de 128. El horizonte de 64 decisiones cubre una presentación completa y el descuento 0,97 favorece la respuesta en pocos segundos. El presupuesto inicial es de 150 000 decisiones. La progresión por fracción de presupuesto permite pasar por las seis etapas. Compruebe las métricas antes de aceptar cada habilidad. Recalibre primero los límites de movimiento y el FOV; modifique el currículo o el presupuesto si un escenario no converge. Para reanudar el mismo entrenamiento detenido vuelva a ejecutar el comando con `--resume`.

El lanzador del proyecto exporta ONNX con el exportador compatible de PyTorch. Copie `results/HeadAttention01/ManateeHeadAttention.onnx` a `Assets/Manatee/MLAgents/Models` y asígnelo al **Model** del hijo. Para evaluar ese archivo sin entrenador elija **Inference Only** y active **Deterministic Inference**. Para volver a entrenar seleccione **Default**.

## Pruebas y métricas

**Manatee → Visual attention → Verify six scenarios** abre la escena preparada y entra en Play. Comprueba las dos políticas, adquisición, empates, desaparición, obstáculos, ambos campos visuales, saturación con acciones extremas, dirección real del ojo y aislamiento del motor. Usa geometría conocida como referencia externa. Cuando hay un modelo de cabeza también evalúa direcciones reservadas y compara el error contra dejar la cabeza en reposo. Este último ensayo aísla la orientación manteniendo fija la pose del cuerpo mientras avanza la Academy.

Durante PPO, ejecute `tensorboard --logdir results`. Las series de **Attention** incluyen error bruto y alcanzable en grados, fracción del tiempo visible dentro de la tolerancia, latencia hasta la primera fijación alcanzada, error durante el reposo, aceleración, esfuerzo contra topes y violaciones. La latencia solo incluye adquisiciones completadas. Para calcular selección y oclusión en una evaluación etiquetada, divida los aciertos por todos los casos de cada tipo. Cuente los cambios correctos dentro de la siguiente decisión tras un cambio de prioridad efectiva y separe la latencia posterior de giro.

Para medir el impacto en locomoción, repita los mismos objetivos y semillas con la cabeza activada y desactivada; mantenga constantes el ONNX del nadador, timestep, física y duración. Compare `Manatee/Success`, `Manatee/CaptureSeconds` por banda, distancia recorrida y eficiencia del CSV de `MLocomotionMetrics`. Compare la diferencia pareada y su intervalo de confianza con el margen de degradación acordado para la aplicación. Las pruebas funcionales por sí solas no estiman ese margen.

