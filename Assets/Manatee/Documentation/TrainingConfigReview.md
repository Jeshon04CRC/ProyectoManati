# Revision del YAML PPO

Archivo activo: MLAgents/Configs/ManateeLocomotion.yaml.
Configuracion anterior conservada sin cambios: MLAgents/Configs/ManateeLocomotion.baseline.yaml.

Esta es una propuesta razonada para una nueva ejecucion, no una configuracion demostrada como optima. No se realizo entrenamiento comparativo durante esta revision.

## time_scale

engine_settings.time_scale solicita la velocidad del reloj de simulacion: 1 es tiempo normal; 5 intenta recorrer cinco segundos simulados por segundo real; 10 intenta diez. El aumento real depende de CPU/GPU, fisica y entrenador. No aumenta los m/s simulados del manati, el premio de captura ni el presupuesto de experiencias. Puede empeorar la simulacion a valores altos.

Se mantiene 1 para validar los cambios recientes de contacto, reinicios y metricas. Despues probar 5 y luego 10, comprobando contactos, capturas, velocidades y rendimiento. No cambiar Fixed Timestep (.02 s) o DecisionPeriod (5) para compensar. Un entrenamiento acelerado debe validarse tambien a time_scale=1.

Con un unico agente y una decision cada .1 segundos simulados, reunir 8192 experiencias requiere aproximadamente 819.2 segundos simulados (13.65 minutos a velocidad real ideal 1). Un millon de experiencias supone aproximadamente 27.8 horas simuladas. Son estimaciones de recogida, no promesas de tiempo real: optimizacion, reinicios y rendimiento modifican la duracion. Un resumen de TensorBoard puede aparecer antes de la primera actualizacion PPO; no confundir metricas registradas con aprendizaje ya efectuado.

## Cambios respecto al baseline

| Campo | Antes | Ahora | Motivo y coste |
|---|---:|---:|---|
| batch_size | 256 | 512 | Minibatches mayores para acciones continuas; hipotesis de menor ruido, no garantia. |
| buffer_size | 4096 | 8192 | Mas experiencias por actualizacion; 16 minibatches por pasada. Mayor espera inicial y menos actualizaciones al mismo presupuesto. |
| gamma | .99 | .995 | El premio de captura a unos 10 segundos conserva ~.606 de su valor descontado, frente a ~.366, a 10 decisiones/s. Puede aumentar la varianza. |
| time_horizon | 128 | 256 | Trayectorias de hasta ~25.6 s de decisiones antes del corte; el valor restante se estima. No equivale al tiempo maximo del episodio ni garantiza credito de largo plazo por si solo. |
| summary_freq | 10000 | 5000 | Observar problemas antes. No cambia la frecuencia de actualizacion del modelo. |

Se conservan learning_rate=.0003 con descenso lineal, beta=.005, epsilon=.2, lambd=.95, tres epocas, red 128x2, normalize=false, recompensa extrinseca de fuerza 1, un millon de experiencias, checkpoints cada 50000 y cinco checkpoints retenidos. Las observaciones ya estan escaladas y no hay evidencia para cambiar la arquitectura ni introducir memoria. No se modificaron las 25 observaciones ni las cinco acciones.

## Como comprobar si mejora

1. Usa run-id nuevo (por ejemplo manatee-capture-tuned-01). No mezcles esta comparacion con --resume de una prueba anterior. Reanudar sigue siendo correcto para continuar una misma prueba, pero ya no seria una comparacion limpia si cambias sus hiperparametros.
2. Empieza con objetivos quietos en una caja cercana y accesible. Confirma capturas y metricas en Play Mode antes de una ejecucion larga.
3. Compara baseline y propuesta con el mismo presupuesto de experiencias, caja, recompensas, velocidad de simulacion y dificultad. Prueba al menos tres semillas del entrenador. El codigo tambien utiliza UnityEngine.Random: registra el estado/condiciones del entorno si necesitas reproducibilidad estricta; --seed por si solo no demuestra que todos los spawns sean identicos.
4. Evalua modelos fuera del entrenamiento a time_scale=1 durante al menos 100 episodios por condicion. Registra tasa de captura, tiempo hasta captura entre exitos, timeout, distancia recorrida y estabilidad fisica. Para metas moviles, registra por separado esos episodios usando el CSV.
5. Usa Manatee/Success como indicador principal junto con tiempo y estabilidad. La recompensa total por si sola no demuestra una politica mejor. El contador del Inspector es acumulado de la ejecucion; para ventanas recientes usa filas CSV o los resumenes de TensorBoard.
6. Si la propuesta no mejora, conserva el baseline o compara un solo cambio a la vez. Si las actualizaciones son demasiado tardias para iterar, vuelve al buffer 4096 manteniendo batch 512. Si hay colapso de rendimiento, investiga recompensa/observaciones y despues prueba learning_rate=.0001 en otra ejecucion. No aumentar la red o el presupuesto automaticamente.

La velocidad del objetivo y la geometria deben ser alcanzables con la fisica actual. El YAML no arregla objetivos dentro de obstaculos ni la ausencia de velocidad del target entre las observaciones del modelo. La heuristica dispone de esa velocidad internamente, pero PPO conserva el contrato original sin ella: la anticipacion de objetivos moviles sigue siendo una limitacion. No hay curriculum automatico conectado a estos campos del Inspector.

## Validacion realizada

Se cargo el YAML con parse_command_line de mlagents.trainers.learn (ML-Agents Python 1.1.0) en manatee-realism, sin iniciar un entrenador ni conectar Unity. Resultado: valido, PPO batch=512, buffer=8192, horizonte=256, gamma=.995, time_scale=1. Se verifico que buffer_size es multiplo de batch_size. La importacion mostro una advertencia de deprecacion de pkg_resources; no impidio validar y no se modificaron dependencias.

La primera comprobacion directa con RunOptions no registro los plugins del entrenador y rechazo el nombre ppo. Se corrigio la comprobacion usando el mismo parser de la CLI, que registra esos plugins. No era un fallo del YAML.

No se midieron convergencia, calidad de la politica, velocidad real ni comportamiento fisico a escalas aceleradas.

Fuentes oficiales:
- https://unity-technologies.github.io/ml-agents/Training-Configuration-File/
- https://unity-technologies.github.io/ml-agents/Python-LLAPI/#engineconfigurationchannel
