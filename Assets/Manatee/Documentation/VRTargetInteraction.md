# Experimento submarino en VR

Abre **03_ManateeVR**. El participante empieza bajo el agua, frente al claro de nado. Usa el joystick para acercarte a las estaciones.

1. Toma una lechuga de la cesta a la izquierda. El manatí nada hacia ti y deja espacio para que se la ofrezcas. Al soltarla o lanzarla, la sigue, la recoge con las aletas y se la come. La cesta repone la porción tras el consumo.
2. Toma la bolsa a la derecha y acércate a una parcela de arena. Inclina la abertura hacia abajo hasta que salgan semillas. El zacate crece en unos cinco segundos. El manatí primero apoya las aletas y se acomoda. Después pasta por matas y pasa a las demás parcelas sembradas.

El manatí sigue un objetivo invisible y puede mirar al participante, a la lechuga y a los puntos de interés entre troncos y rocas. Descansa de 15 a 20 segundos y puede interrumpir el descanso cuando detecta actividad. Entre respiraciones espera de 40 a 60 segundos. Si llega el momento durante una comida, termina la lechuga o las parcelas que está pastando antes de subir. Las ondas señalan dónde asoma el hocico.

## Prueba en el editor

Usa **Manatee → Verificar experimento VR** para simular el lanzamiento de una lechuga y el vertido de la bolsa. La prueba también comprueba el pastoreo, el descanso y la respiración. El agarre y la locomoción con los mandos se comprueban en el visor.

En la jerarquía, **Nado y percepción** contiene el componente MVRManateeExperiment y el recorrido. **Estaciones del experimento** contiene la cesta, la bolsa y las tres parcelas. El manatí proviene de **Laguna clara** de la escena 02 e incluye la política ManatiMixedShowcase.
