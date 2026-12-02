# Trayectoria directa en 3D

> Configuracion historica sustituida por el sistema mixto de recompensa positiva. Ver MixedApproach.md: ya no se descuentan costes de trayectoria; PathReward es ahora un bonus por progreso nuevo. Los comandos de este documento corresponden al experimento anterior.

Se conserva el progreso hacia el target, la captura inmediata (+10 por defecto), el limite de episodio y las secciones anteriores. Se agrega una seccion PathReward no positiva: una trayectoria directa conserva toda la recompensa de progreso; una trayectoria indirecta recibe descuentos. No se premia quedarse quieto.

Para un paso desde A hasta B y el mismo target T:

- progreso = distancia(A,T) - distancia(B,T).
- recorrido extra = max(0, distancia(A,B) - progreso).
- coste de recorrido = recorrido extra * excessTravelPenaltyPerMetre (0.5 por defecto).
- Para targets quietos: desviacion = distancia de B al segmento entre inicio del episodio y T, en 3D. Coste adicional = min(2, max(0, desviacion - tolerancia)) * pathDeviationPenaltyPerSecond * dt. Tolerancia 0.25 m, coeficiente 0.1 por defecto.

Un desplazamiento directamente hacia el target no tiene recorrido extra. Avanzar horizontalmente cuando el objetivo esta elevado o hundido si lo tiene, y ademas se aparta del segmento. El coste es continuo, sin una barrera que anule toda la recompensa. Retroceder y volver tiene progreso neto cero y coste de recorrido positivo; no crea un ciclo rentable.

Los objetivos moviles usan el mismo snapshot del target para ambos extremos del paso, sin atribuir al animal el progreso del objetivo. Se aplica coste por recorrido extra hacia esa posicion, pero no el corredor fijo: perseguir un objetivo que se mueve puede requerir curvas. Su desviacion registrada es respecto al segmento de persecucion local; no comparar directamente esa metrica con episodios de target quieto.

Se conserva la fuerza del motor y el contrato de 25 observaciones / 5 acciones. El corredor se usa como criterio de recompensa y no agrega observaciones de ruta. El modelo recibe direccion/distancia del objetivo y velocidad; no conoce explicitamente su desviacion respecto a la linea inicial. La recompensa favorece una ruta directa, pero no impone una trayectoria geometrica ni garantiza rectitud perfecta. La baja autoridad vertical identificada en AnticipationDiagnosis.md sigue siendo una limitacion fisica. Usar objetivos alcanzables, con camino despejado y diferencias de altura que exijan nadar.

## Inspector y metricas

En MLocomotionAgent: Straight 3D approach > Enable Straight Path Reward. Los valores por defecto se aplican a los campos nuevos. Durante Play, activar Gizmos en Scene muestra una linea amarilla hacia el target (desde el inicio para objetivos quietos, desde el cuerpo para moviles).

Cada episodio incorpora pathReward, meanPathDeviation y peakPathDeviation en el historial del Inspector. CSV agrega path_reward, mean_path_deviation y peak_path_deviation al final; el total incluye PathReward. TensorBoard: Manatee/PathReward, Manatee/MeanPathDeviation y Manatee/PeakPathDeviation. La desviacion se mide en metros y la media se pondera por tiempo. Captura mantiene su premio completo, pero una captura por una ruta indirecta tendra menor recompensa acumulada por estos costes.

## Entrenar desde el modelo existente

Fuera de Play: agente habilitado, manual deshabilitado, Behavior Type = Default, Enable Straight Path Reward activado. Empezar con Moving Target Probability = 0. Colocar el box para obtener objetivos por encima y por debajo del cuerpo, con espacio libre para bajar. No modificar parametros de recompensas a mitad de la comparacion.

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python "Assets\Manatee\MLAgents\Tools\train_manatee.py" "Assets\Manatee\MLAgents\Configs\ManateeLocomotion.straight.yaml" --run-id=manatee-straight-01 --initialize-from=manatee-anticipation-01
```

Pulsar Play cuando el entrenador lo solicite. El YAML nuevo mantiene arquitectura y parametros de fine-tuning, presupuesto 300000 y time_scale: 1 explicito. No modifica el YAML anterior. Para continuar esta nueva ejecucion, sustituir --initialize-from=manatee-anticipation-01 por --resume. No usar --force. Tras detener y exportar correctamente, copiar results/manatee-straight-01/ManateeLocomotion.onnx a Assets, asignarlo en Behavior Parameters y usar Inference Only.

Comparar capturas y desviacion media/maxima en los mismos objetivos quietos: arriba, abajo, lateral y diagonal. Una penalizacion menor sin capturas no es una mejora. El presupuesto de pasos no garantiza aprendizaje suficiente.

Validacion: pruebas de los metodos de produccion extraidos con shim matematico (ascenso/descenso directo frente a avance horizontal, reposo, retroceso, sobrepaso, segmento nulo y viaje de ida/vuelta); contrato 25/5 y pruebas previas de marcha. Compilacion de runtime y editor con Roslyn de Unity. No se ejecuto un entrenamiento ni una prueba fisica en Play Mode como parte de este cambio.
