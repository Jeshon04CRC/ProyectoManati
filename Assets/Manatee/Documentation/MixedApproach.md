# Captura + acercamiento + bonus de trayectoria

> Experimento anterior. La escena actual y el motor usan la configuracion de ProgressiveTraining.md. Para un nuevo entrenamiento utilizar ManateeLocomotion.progressive.yaml.

El sistema mixto reemplaza las penalizaciones de trayectoria del experimento straight. Valores en la escena de entrenamiento:

- Captura: +10 y fin inmediato del episodio, como antes.
- Acercamiento: +0.5 por metro de reduccion de distancia en 3D. Alejarse resta a la misma tasa.
- Trayectoria: hasta +0.5 adicional por metro de progreso nuevo siguiendo la linea. Nunca resta recompensa.
- Tiempo: se conserva -0.01 por segundo. Timeout/TooFar conservan -1.
- Enable Approach Shaping = false: desactivadas las secciones anteriores de altura/giro, incluyendo sus costes por demora. Esos controles siguen disponibles para experimentos separados.

El bonus usa progreso/recorrido al cuadrado como medida de alineacion y una atenuacion continua fuera del corredor de 0.25 m. No es una frontera binaria. Un metro de progreso perfectamente alineado dentro del corredor suma +0.5 base y +0.5 extra. Aproximarse desde abajo conserva el progreso base aunque no siga la linea. La captura sigue siendo el mayor premio individual.

Solo el progreso neto que supera el mejor acumulado del episodio gana bonus. Retroceder y regresar no vuelve a cobrar por el mismo progreso. El movimiento del target no se suma al progreso: se compara la posicion anterior y nueva del cuerpo contra un mismo snapshot del objetivo. Para targets moviles se usa alineacion de persecucion local, sin corredor fijo; para targets quietos, el segmento inicial hacia el target. No hay premio por estar quieto sobre la linea.

PathReward en Inspector, CSV y TensorBoard ahora representa el bonus positivo. MeanPathDeviation y PeakPathDeviation siguen disponibles. No comparar la recompensa total con el experimento straight como si fueran identicas. Medir capturas y desviacion en los mismos objetivos. Las fuerzas, 25 observaciones y 5 acciones se conservan; el aprendizaje y la capacidad vertical del motor aun limitan la trayectoria final.

## Nueva ejecucion desde cero

Detener primero el entrenador anterior con Ctrl+C y esperar el guardado, luego salir de Play. Esperar la compilacion y comprobar en MLocomotionAgent: Enable Straight Path Reward activado, Straight Path Bonus Per Metre 0.5, Enable Approach Shaping desactivado. Behavior Type = Default, manual deshabilitado. Empezar con targets quietos (Moving Target Probability = 0) y alturas alcanzables.

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python "Assets\Manatee\MLAgents\Tools\train_manatee.py" "Assets\Manatee\MLAgents\Configs\ManateeLocomotion.mixed.yaml" --run-id=manatee-mixed-01
```

Pulsar Play cuando lo solicite. La configuracion nueva es para inicio desde cero: learning_rate 0.0003, max_steps 1000000 y time_scale 1. No se alteran los YAML anteriores ni se sobrescriben resultados. Para continuar esta misma ejecucion posteriormente agregar --resume. El ONNX anterior no cambia por editar recompensas: exportar y asignar el nuevo results/manatee-mixed-01/ManateeLocomotion.onnx para evaluar.

Validacion: pruebas matematicas extraidas del codigo de produccion para orden de recompensas, ascenso/descenso, ausencia de bonus inmovil o por repetir progreso, y contrato 25/5; compilacion runtime/editor de Unity con Roslyn; lectura del YAML con el parser de ML-Agents. No se ejecuto entrenamiento ni validacion fisica en Play Mode.
