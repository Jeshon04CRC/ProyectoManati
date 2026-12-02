# Reentrenamiento: alturas equilibradas y persecucion

## Escena y compatibilidad

Abre Assets/Manatee/Scenes/04_LocomotionRetraining.unity. Es una copia independiente de la escena GUARDADA 01_LocomotionTraining: no incluye cambios que siguieran sin guardar en el editor. Los modelos anteriores y las escenas originales se conservan.

La escena nueva configura:
- Behavior Name: ManateeLocomotionPursuit; Behavior Type: Default; Model: None.
- 28 observaciones y cinco acciones continuas. Las primeras 25 conservan su orden y escala.
- Observe Target Relative Velocity activo: agrega velocidad relativa local (target - cuerpo), dividida por maxForwardSpeed y limitada en magnitud a 2.
- Infinite Session desactivado; episodios de 45 s. No agregues TargetRespawnInFront ni ComparisonManager durante el entrenamiento.
- Rigidbody con deteccion continua; motor, fuerzas, amortiguacion, marcha y animaciones originales.
- Inicio a Y=4.5 m; antes era Y=1.12 m. El box guardado abarca Y=0.3..9.7: la mayor parte estaba por encima del inicio anterior.
- Distancias de spawn 3..12 m y 2048 intentos.

Este perfil necesita un modelo nuevo desde cero. No uses --initialize-from con un checkpoint de 25 entradas: cambia el tamaño de la primera capa. Para el ONNX anterior desactiva Observe Target Relative Velocity y usa Vector Observation Size=25 antes de Play. Para el nuevo activa la opcion y usa 28. El modelo asignado debe corresponder tambien a ese contrato.

ManateeComparisonManager admite ambos contratos segun el agente. Conserva su comparacion PPO/Heuristic con objetivos estaticos; no es un evaluador de dos ONNX simultaneos.

## Distribucion vertical

Balanced Height Sampling divide Y local de un box vertical en tres franjas. Admite rotacion horizontal de la arena, pero rechaza inclinaciones que dejarian de representar la altura.

Spawn Height Range limita la fraccion util (0 fondo, 1 techo). Lower Band Top y Middle Band Top separan las franjas. Height Band Weights define las proporciones inferior/central/superior: por defecto 1/1/1; 2/1/1 enfatiza abajo; cero excluye una franja.

Se elige una cuota y despues una posicion aleatoria en ella. Si los filtros impiden ocupar esa franja, NO se sustituye por otra mas facil. El episodio se pausa y muestra rechazos por limites/agua, distancia/altura, cuerpo, obstaculos y corredor. Corrige el volumen/filtros y reinicia Play.

Balance Static Moving Episodes y Moving Target Probability=0.5 equilibran ambos tipos. Las cuotas verticales se llevan por separado: 120 episodios validos con los valores predeterminados producen 20 de cada combinacion.

El box debe estar dentro del agua o tener Spawn Water Volume asignado. Se comprueban esfera del target, colliders solidos y corredor directo. Son filtros geometricos, no una prueba de que una politica concreta pueda alcanzar cada punto. No se eliminan suelo ni colisiones.

## Movimiento y recompensas

Los targets moviles eligen waypoints aleatorios en su franja. La mitad de las elecciones intenta un trayecto horizontal; la otra permite variacion vertical. Se vuelven a comprobar limites y obstaculos. Keep Moving Target In Band conserva persecuciones bajas; puede desactivarse para cruzar alturas.

La velocidad se sortea en 0.15..0.55 m/s por episodio, limitada al 65% de maxForwardSpeed. Los inferiores quedan tambien por debajo del 65% de bottomMaxSpeed cuando la marcha esta activa: con 0.35 m/s, el limite es 0.2275 m/s. El componente vertical se limita a 0.18 m/s y se suavizan los cambios. Esto no aumenta fuerzas ni velocidad del animal.

Se activan las recompensas existentes de progreso vertical y orientacion con coeficientes moderados. Reducir error vertical da credito arriba y abajo; el coste por mantenerlo favorece corregir temprano. Se mantiene el bonus de trayectoria directa.

Efficiency Shaping agrega un bonus pequeño por NUEVO progreso de cierre durante persecucion, solo cuando el animal tambien se acerca; mayor coste temporal al perseguir; y costes pequeños por desplazamiento sin progreso y cambios grandes de acciones. No se premia simplemente ir rapido ni se inyectan aceleraciones ocultas. Se conserva la heuristica y el motor fisico.

## Entrenar

En Anaconda Prompt, con Unity fuera de Play:

~~~bat
conda activate manatee-realism
cd /d "G:/Realidad Virtual/Unity/ProyectoManati"
python "Assets/Manatee/MLAgents/Tools/train_manatee.py" "Assets/Manatee/MLAgents/Configs/ManateeLocomotion.pursuit.yaml" --run-id=manatee-height-pursuit-01
~~~

Abre 04_LocomotionRetraining y pulsa Play cuando el entrenador lo pida. El lanzador conserva la correccion de exportacion ONNX del proyecto. El YAML fue validado con ML-Agents instalado.

El presupuesto inicial es 2 millones de experiencias, no una promesa de convergencia. time_scale=1 permite inspeccionar la fisica; despues puede aumentarse sin cambiar Fixed Timestep ni DecisionPeriod. No uses --force. Para continuar ESTA ejecucion, agrega --resume al mismo comando.

La salida sera results/manatee-height-pursuit-01/ManateeLocomotionPursuit.onnx. Copiala a Assets con un nombre nuevo; no reemplaces ManateeLocomotion.onnx. Usa 28 observaciones e Inference Only.

## Comprobar y comparar

1. En Play selecciona PhysicsRoot. El Inspector muestra contadores por altura, banda y rechazos.
2. Pulsa "Auditar 60 posiciones por banda (sin mover el target)". Informa posiciones validas y rangos Y con los colliders reales; preserva el estado aleatorio y no cambia cuotas ni objetivos.
3. Los gizmos muestran las franjas: cian abajo, amarillo centro y magenta arriba.
4. MLocomotionMetrics muestra grupos por altura/movimiento para toda la sesion, ademas del historial de los ultimos 30.
5. Compara exito y tiempo de captura POR FRANJA Y TIPO. El tiempo medio de captura excluye fallos: acompáñalo del porcentaje de exito.
6. CSV/TensorBoard incluyen eficiencia, velocidad media/desviacion, aceleracion maxima, recorrido del target, contactos y acciones bruscas. Los contactos incluyen apoyo legitimo en el suelo y no equivalen necesariamente a errores. Path Efficiency = distancia inicial/recorrido (limitada a 1): referencia de rectitud para estaticos, no ruta optima exacta para moviles.

~~~bat
python "Assets/Manatee/MLAgents/Tools/summarize_locomotion.py" "C:/ruta/anterior.csv" "C:/ruta/nuevo.csv" --output "comparacion.json"
~~~

Evalua ambos modelos con la misma fisica, limites, cuotas, velocidades y frecuencia de decisiones; cambia solo modelo y contrato 25/28. Usa Inference Only y suficientes episodios (por ejemplo, 100 por combinacion). Los CSV antiguos sin altura/nuevas medidas quedan como Unclassified/null: vuelve a evaluar el modelo viejo con el codigo nuevo para obtenerlas.

Las trayectorias moviles se validan respecto al animal: una misma semilla no garantiza recorridos identicos con politicas diferentes. Las cuotas permiten comparar distribuciones; una comparacion de recorridos exactamente iguales requeriria reproducir trayectorias grabadas. Repite sesiones y comprueba que no empeore centro/arriba.

## Validacion y limites

- Compilacion runtime/Editor con Roslyn y referencias de Unity.
- YAML aceptado por el parser del entorno manatee-realism; escena validada como YAML con IDs unicos y contrato correcto.
- Resumen CSV probado con datos sinteticos: fallos incluidos, interrupciones excluidas y campos ausentes conservados como null.
- Hashes SHA256 de los cuatro ONNX/PT anteriores sin cambios.
- Verificador ampliado: cuotas, velocidad/altura, franjas imposibles y contrato 25/28.
- Unity batch salio con codigo 1 antes de ejecutar las pruebas, sin diagnostico especifico. Las pruebas fisicas y la auditoria real quedan pendientes en el editor: Manatee > Verify locomotion y boton de auditoria.
- No se ha ejecutado un entrenamiento largo ni se afirma que ya exista un modelo mejorado.
