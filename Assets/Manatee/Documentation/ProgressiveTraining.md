# Entrenamiento recomendado: capturas progresivas

Esta configuracion sustituye las recomendaciones de los experimentos anticipation, straight y mixed. No se borran modelos ni resultados anteriores. El motor cambio: evaluar modelos antiguos con la nueva fisica no es una comparacion equivalente.

## Cambios aplicados

- Inicio del manati: (109.9, 5, 130.5), suspendido en lugar de casi apoyado en el fondo.
- Box: centro (109.9, 5, 133.5), size (16, 8, 16). Limita las muestras de las etapas; no se muestrea uniformemente todo el volumen mientras Use Training Stages este activo.
- Motor: Vertical Acceleration 4.5, Vertical Response 3, Max Yaw Rate 45, Yaw Damping 0.8. El giro aprovecha toda la envolvente suave de la brazada; la ayuda frontal conserva su ventana original. Cada orden se suaviza independientemente para que cambiar esfuerzo/cadencia no retrase el giro o ascenso.
- Las fuerzas siguen dependiendo exclusivamente de las acciones del agente: no hay piloto que mire el target ni teletransporte durante la locomocion. Se conserva un Rigidbody y el contrato 25 observaciones / 5 acciones.
- Estimacion analitica vertical con orden maxima sostenida, cuerpo nivelado y sin contactos: de aproximadamente 0.10 a 0.37 m/s en promedio estacionario. No es una medicion en Unity ni una garantia de velocidad para una politica aprendida.
- Behavior Type = Default; inferencia determinista activada para comparaciones posteriores. Probabilidad de target movil = 0.

## Recompensas

Captura +1 y fin inmediato; progreso firmado +0.05 por metro que reduce la distancia 3D; tiempo -0.005/s; fallo -0.1. El premio de captura sigue dominando una aproximacion de 3-7 m. No hay bonus de linea ni shaping separado de altura/giro durante este entrenamiento. Esto permite girar y corregir altura sin penalizar la curva necesaria.

El bonus opcional de linea queda configurado en 0.01 por metro, desactivado. Considerarlo solo despues de dominar capturas en todas las direcciones, en una ejecucion separada. No cambiar recompensas mientras se usa el umbral de avance automatico de este YAML, porque ese umbral depende de su escala.

## Cuatro etapas automaticas

| Etapa | Posiciones respecto al inicio |
| --- | --- |
| 0 Front | Distancia horizontal 3-5 m, angulo +/-20 grados, altura +/-0.4 m |
| 1 Height | Distancia 3-5 m, angulo +/-35 grados, altura positiva o negativa de 1.8-2.8 m |
| 2 Sides | Distancia 3-7 m, angulos a izquierda/derecha entre 40 y 100 grados, altura +/-0.8 m |
| 3 Combined | Distancia 3-7 m, angulo +/-120 grados, altura +/-3 m |

Se conserva un 20% de muestras de etapas anteriores para reducir olvido. En cada etapa, las muestras son equilibradas en probabilidad entre signos de altura y giro. El box puede recortar las muestras si se mueve o reduce; conservar el box entregado durante el experimento. No se comprueba automaticamente que cada segmento este libre de rocas: revisar visualmente el area de entrenamiento.

El parametro approach_stage del entrenador controla la etapa. Cambia cuando la media de recompensa supera 0.8 con una ventana minima de 100 episodios y suavizado, al reset. Es un criterio de recompensa, NO un 80% exacto de capturas. El YAML tiene un presupuesto total de un millon de pasos: no garantiza alcanzar la ultima etapa. Si no progresa, mirar capturas por direccion y motor antes de aumentar pasos.

Sin entrenador, Preview Training Stage selecciona la dificultad; no modifica las acciones del ONNX. Para evaluar un modelo final usar Inference Only y preview 3. El valor inicial 0 solo prueba objetivos faciles.

## Ejecutar desde cero

Si hay entrenamiento anterior activo, detener con Ctrl+C y esperar a que guarde. Salir de Play. Abrir/reabrir la escena 01_LocomotionTraining para cargar los valores guardados, evitando sobrescribirlos con una version vieja de la escena abierta.

```bat
conda activate manatee-realism
cd /d "G:\Realidad Virtual\Unity\ProyectoManati"
python "Assets\Manatee\MLAgents\Tools\train_manatee.py" "Assets\Manatee\MLAgents\Configs\ManateeLocomotion.progressive.yaml" --run-id=manatee-progressive-01
```

Pulsar Play cuando el entrenador lo solicite. El nuevo YAML usa time_scale: 1 explicito, PPO learning_rate 0.0003 y la misma arquitectura. No iniciar con initialize-from ni resume la primera vez. Para continuar esta misma ejecucion posteriormente agregar --resume. Al evaluar copiar y asignar results/manatee-progressive-01/ManateeLocomotion.onnx; los modelos viejos no incorporan este entrenamiento.

## Verificacion y metricas

Manatee/Success y Manatee/Success/Front, Up, Down, Left, Right, mas Manatee/TrainingStage. La clasificacion usa la posicion inicial: altura >=1.5 m tiene prioridad sobre lateralidad >=40 grados. En CSV/historial se agregan trainingStage y targetSector (columnas training_stage, target_sector), para distinguir etapas y direcciones. Conservar tambien duracion y desviacion; la recompensa total ya no es comparable con los experimentos anteriores.

Pruebas completadas: compilacion C# runtime/editor con Roslyn de Unity, parser real de ML-Agents para el nuevo curriculum, 4.004 muestras del metodo de lecciones dentro del box, signos equilibrados, pruebas previas de recompensas y contrato 25/5.

Se ampliaron las pruebas fisicas del menu Manatee > Verify locomotion con ascenso/descenso de ocho segundos y simetria en agua libre. Ejecutar desde Edit Mode; entra y sale de Play y genera Documentation/VerificationResults.txt. La ejecucion batch intentada no alcanzo las pruebas: el log ProgressiveUnityVerification.log registra un error de handshake de licencias (protocolo 1.18.1) y salida del editor. Por tanto las pruebas fisicas, el aspecto visual y el aprendizaje final siguen pendientes de validacion en Unity. No se ha iniciado un entrenamiento automaticamente.
