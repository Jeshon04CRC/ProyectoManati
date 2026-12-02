# Recompensas y metricas por episodio

Cada sesion de entrenamiento se trata como un episodio de ML-Agents. Se conserva la recompensa por acercarse al objetivo. Tocar el objetivo ahora da un premio terminal y ejecuta EndEpisode como exito, tanto para objetivos quietos como moviles. No es necesario detenerse ni mantener el contacto.

## Secciones de recompensa

En MLocomotionAgent > Reward sections:

- Approach Reward Per Metre = 0.5: recompensa por reducir distancia mediante el movimiento del manati; alejarse resta. El desplazamiento del target por si solo no genera progreso.
- Time Penalty Per Second = 0.01: resta 0.01 por segundo.
- Capture Reward = 10: premio adicional al tocar el target, aplicado una sola vez antes de finalizar.
- Failure Penalty = 1: resta 1 si se agota el tiempo o se supera la distancia de fallo.

La recompensa total es la suma de estas secciones. El premio de captura es configurable. Un episodio Captured es un intento satisfactorio, no una garantia de que el modelo completo ya haya aprendido.

## Contacto y cierre

La escena 01_LocomotionTraining incorpora un SphereCollider de radio local .5 en TrainingTarget, configurado como trigger y enlazado al agente. No bloquea al manati. Se detecta el contacto del collider del cuerpo con el target mediante callbacks y comprobacion geometrica, antes y despues de mover el objetivo. Los callbacks registran el contacto y el episodio termina en el siguiente FixedUpdate (normalmente hasta .02 segundos), evitando reiniciar el Rigidbody dentro del procesamiento de colisiones.

Target Contact Collider puede asignarse manualmente en otras escenas; si queda vacio se busca al inicializar en TrainingTarget y sus hijos. Sin un collider util se usa Success Radius como alternativa de proximidad al centro. Por tanto, para exigir contacto geometrico, manten el collider del target activo y correctamente asignado. Los huesos y aletas visuales no son colliders y no detectan contacto por si solos.

Success Speed, Hold Duration y Moving Capture Hold se eliminaron porque no intervenian en la captura. Un guardado de episodio impide aplicar dos veces el premio. La captura tiene prioridad sobre timeout/distancia de fallo si coinciden en el mismo paso.

## Donde ver las metricas

Selecciona PhysicsRoot en Play Mode y abre MLocomotionAgent. Las opciones Log Episode Summary y Export Episode Csv y el historial estan en el componente MLocomotionMetrics del mismo objeto:

1. **Metricas por episodio** muestra tiempo y recompensa del episodio actual, exitos/completados y porcentaje de exito.
2. **Historial (ultimos 30)** permite desplegar cada registro. Incluye numero de episodio, resultado, target movil o quieto, duracion, recompensa total y por seccion, distancia inicial/final/minima entre centros, metros recorridos y velocidad maxima.
3. **Console** recibe una linea por episodio si Log Episode Summary esta activado; no hay logs por frame.
4. **CSV de esta ejecucion** muestra una ruta seleccionable cuando se guarda el primer episodio. Con Export Episode Csv activo se guarda cada episodio bajo Application.persistentDataPath/ManateeMetrics/episodes-*.csv. Cada inicializacion del agente usa un archivo nuevo. El historial del Inspector es acotado, pero el CSV conserva todas las filas, incluidas las interrupciones.
5. Durante entrenamiento conectado, StatsRecorder envia Manatee/Success, EpisodeSeconds, ApproachReward, TerminalReward y TravelledMetres al entrenador. Estas curvas se agregan en sus intervalos de resumen; el CSV es el detalle individual de cada episodio.

Resultados:
- Captured: objetivo tocado; premio de captura; cuenta como exito.
- Timeout: tiempo agotado; penalizacion terminal.
- TooFar: distancia limite superada; penalizacion terminal.
- Interrupted: agente desactivado antes de terminar; sin premio/penalizacion terminal y excluido de la tasa de exito.

Las metricas se capturan antes de EndEpisode para evitar perder la recompensa cuando ML-Agents reinicia sus contadores. El recorrido no incluye el teletransporte de reinicio. La escritura CSV ocurre una vez por episodio y puede causar una pequena pausa de E/S; desactiva exportacion y Console durante mediciones de rendimiento VR. Si falla la escritura, se avisa una vez y el entrenamiento continua con historial en memoria.

La escena mantiene sus controles anteriores: activa MLocomotionAgent para entrenar; el conductor manual cede automaticamente. Conservadas las 25 observaciones y cinco acciones.

## Validacion

Compilacion C# de runtime y Editor (incluyendo el Inspector y verificador) correcta con Roslyn y referencias de Unity instaladas. Comprobaciones estaticas de contrato y referencias de escena correctas.

Se incorporaron pruebas en Manatee > Verify locomotion para captura a velocidad alta sin espera, premio y suma de secciones antes del reset, ausencia de captura duplicada, timeout e interrupciones excluidas del porcentaje. Estas pruebas de Play Mode estan pendientes de ejecucion: el arranque por lotes de Unity no funciono en este entorno. Tampoco se afirma haber generado un CSV real de entrenamiento ni haber comprobado las curvas del entrenador durante esta tarea.

Actualizacion 28-10-2026: el agente incluye ahora Height Reward y Heading Reward para favorecer correcciones tempranas de altura y orientacion. La recompensa total suma tambien estas dos secciones. Se registran en CSV/Inspector/TensorBoard. Consulta CoordinatedApproach.md para ajustes y entrenamiento desde el checkpoint existente; el ONNX congelado no cambia sus decisiones por modificar recompensas.

## Separacion de metricas (01-11-2026)

MLocomotionMetrics.cs contiene el modelo de registro, historial acotado, contadores de exito, StatsRecorder, resumen de consola y escritura CSV. Es un MonoBehaviour independiente en el mismo objeto del agente. RequireComponent lo agrega en agentes nuevos; los agentes existentes lo resuelven o crean al utilizarlo. La escena de entrenamiento ya lo incorpora con sus opciones conservadas. El agente calcula las recompensas y entrega una instantanea antes de EndEpisode. Se actualizaron el Inspector, el verificador y los valores serializados de la escena de entrenamiento.

Se conservaron Min/Max Distance, Target Angle/Height y las etapas: siguen siendo utilizados cuando no se asigna Target Spawn Box. Las recompensas opcionales tambien siguen teniendo uso aunque sus interruptores esten desactivados.

Validacion de esta refactorizacion: compilacion Roslyn de Assembly-CSharp y Assembly-CSharp-Editor con las referencias locales de Unity correcta. Pruebas de Play Mode no ejecutadas.