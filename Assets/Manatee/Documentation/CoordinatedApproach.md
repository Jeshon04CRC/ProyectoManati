# Aproximacion coordinada: altura y giros desde lejos

Cambios del 28-10-2026. La trayectoria descrita por el usuario es compatible con una politica que aprendio a maximizar el acercamiento total y la captura sin corregir pronto la altura. No se ha reproducido visualmente esa trayectoria en este entorno; no se atribuye exclusivamente al YAML. La accion vertical y el giro ya existen, pero una animacion nueva no cambia las decisiones del ONNX.

## Implementacion

MLocomotionAgent incorpora Coordinated approach rewards, activado por defecto:
- Height Progress Reward Per Metre=.3: premia reducir el error absoluto de altura aunque el target siga lejos horizontalmente; aumentar ese error resta.
- Heading Progress Reward=.15: premia mejorar la alineacion horizontal mediante rotacion. Se compara la orientacion antes/despues contra la misma direccion de referencia; el desplazamiento lateral no se cuenta como giro.
- Height Delay Penalty=.02: coste por segundo y metro de error de altura pendiente, limitado a 2 m. Favorece empezar pronto en lugar de reservar toda la correccion para el final.
- Heading Delay Penalty=.015: coste por segundo proporcional a 1-cos(angulo horizontal).
- Ambas comparaciones de progreso usan el target del paso anterior; su movimiento por si solo no da recompensa positiva. Los costes por error pendiente si dependen de la dificultad actual.

Se mantienen recompensa por acercamiento, captura +10, acciones/observaciones, fisica y controlador unico. No se introdujo un piloto automatico ni se sobrescriben las acciones del ONNX. Los nuevos terminos son hipotesis de shaping que necesitan evaluacion; pueden perjudicar rodeos necesarios ante obstaculos. Desactivar Enable Approach Shaping recupera la recompensa anterior.

Las nuevas secciones heightReward/headingReward aparecen en historial, Console, columnas height_reward/heading_reward del CSV y curvas Manatee/HeightReward y Manatee/HeadingReward. La suma de recompensa total ahora incluye ambas; no comparar directamente el total antiguo y nuevo sin considerar el cambio. Priorizar captura, estabilidad y forma de la trayectoria.

MBodyVisual incorpora Swimming anticipation: Vertical Anticipation Degrees=2 y Steering Anticipation=.3. La pose responde suavemente al comando ya filtrado mientras la velocidad se acumula. El giro visual no desaparece totalmente entre brazadas. Se conservan limites articulares y transicion al fondo; no mueve el collider ni hace que la politica decida antes. Poner ambos valores a cero recupera el tratamiento visual anterior.

## Afinar el modelo existente

Existe results/manatee-capture-01/ManateeLocomotion/checkpoint.pt. La configuracion guardada conserva red 128x2, sin memoria ni normalizacion. Se creo MLAgents/Configs/ManateeLocomotion.anticipation.yaml con esa arquitectura, learning_rate=.0001, presupuesto inicial de 300000 experiencias y time_scale=1. El YAML anterior, incluido su bloque engine_settings comentado por el usuario, no se modifico.

Fuera de Play Mode, comprueba:
- MLocomotionAgent activo; Behavior Type=Default para entrenar; Enable Approach Shaping=true.
- El volumen debe contener objetivos por encima Y por debajo del cuerpo inicial, fuera del fondo/rocas. El cuerpo debe empezar suficientemente elevado para poder bajar.
- Diferencias minimas de altura dentro del alcance de los colliders permiten capturar sin desplazarse verticalmente. Se necesita variedad suficiente, pero alcanzable con el motor actual.
- Empieza con targets quietos. Incluye tambien objetivos a izquierda y derecha a distancias moderadas. No elevar la dificultad de altura y velocidad a la vez.

Desde Anaconda Prompt:

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python "Assets\Manatee\MLAgents\Tools\train_manatee.py" "Assets\Manatee\MLAgents\Configs\ManateeLocomotion.anticipation.yaml" --run-id=manatee-anticipation-01 --initialize-from=manatee-capture-01
```

Pulsa Play cuando lo pida. Usa el lanzador compatible de ONNX. Initialize-from reutiliza el checkpoint en una ejecucion nueva; no uses --resume para crear esa nueva prueba ni --force sobre el modelo anterior. Para continuar posteriormente esa misma prueba, usa el mismo run-id y --resume, quitando initialize-from.

El ONNX actual no aprende durante Inference Only: hay que generar y asignar el nuevo ONNX tras el ajuste. No se ha iniciado entrenamiento automaticamente.

## Aceptacion y limites

Comparar el viejo y nuevo modelo en las mismas escenas: objetivo alto, bajo, a izquierda/derecha, diagonal con altura y objetivo directamente arriba/abajo. Observar si empieza a cambiar altura/orientacion mientras aun avanza, en lugar de llegar debajo y corregir al final. Revisar capturas y colisiones ademas de las curvas. Reservar una prueba con obstaculos para detectar si la recompensa de orientacion dificulta rodearlos.

La fuerza vertical actual es lenta y sigue las brazadas; si ya solicita vertical desde lejos pero tarda en moverse, el limite puede ser fisico. No se aumento fuerza ni velocidad automaticamente porque alteraria la dinamica que aprendio el modelo. Tampoco se verifico en Play Mode que las nuevas recompensas logren una trayectoria mas natural.

Validacion: pruebas matematicas del metodo real ApproachProgress extraido y compilado con un shim de vectores: signos de ascenso/descenso y giro, penalizacion al alejarse en altura, ausencia de progreso estando inmovil y caso vertical sin rumbo horizontal. Pasaron las pruebas existentes de gait/contrato. Parser real de ML-Agents acepta el nuevo YAML y sus argumentos de inicializacion. Ver CompilationResults.txt para compilacion C#.

Fuentes oficiales: https://unity-technologies.github.io/ml-agents/Learning-Environment-Design-Agents/ y https://unity-technologies.github.io/ml-agents/Training-ML-Agents/ . Las recompensas cambian aprendizaje, no inferencia de un modelo congelado; initialize-from permite arrancar una nueva ejecucion desde una anterior.
