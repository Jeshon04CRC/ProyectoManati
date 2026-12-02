# Diagnostico de altura: 2026-10-28

La escena guardada usa InferenceOnly (enum 2 en el paquete instalado). Su modelo, Scripts/AI/ONNX/ManateeLocomotion 1.onnx, coincide por SHA256 con results/manatee-anticipation-01/ManateeLocomotion.onnx: 1E31A95F4004C9EBC5FDACD7ECC17D5D4952641B9BD8D6C3741C3B5034C9FAA2.

Se evaluo deterministic_continuous_actions con onnx.reference.ReferenceEvaluator: observaciones de reposo, fases cero (cosenos 1), direccion normalizada al objetivo y distancia/60; resto cero. Objetivo 3 m arriba:

| Distancia horizontal | Accion vertical |
| --- | --- |
| 12 m | -0.006 |
| 6 m | 0.084 |
| 2 m | 0.369 |

Con objetivo 3 m abajo, las acciones respectivas fueron -0.127, -0.147 y -0.128. La respuesta no es simetrica. Son pruebas sinteticas del modelo, no trayectorias medidas en Unity ni pruebas de exito. La escena tiene inferencia determinista desactivada, por lo que sus muestras individuales pueden diferir.

El motor aplica FlipperWave * 0.4 * FlipperVertical * verticalAcceleration. La escena conserva aceleracion 1.2, resistencia Y 1.5, brazada 1.1 s, reposo 0.7 s y respuesta 1. Con orden maxima constante, cuerpo nivelado y sin contacto, la estimacion de velocidad vertical media estacionaria es 0.4*1.2*0.5*(1.1/1.8)/1.5 = 0.098 m/s. No representa una medida fisica real. Los filtros retrasan ademas el inicio. Una orden pequena produce aun menos movimiento.

El Inspector de MLocomotionAgent ahora muestra durante Play: tipo de comportamiento, altura pendiente, distancia horizontal, orden vertical y filtrada, aleta/onda, velocidad vertical mundial y mezcla de apoyo en fondo. Observar varias brazadas: orden casi cero desde lejos apunta a la politica; orden significativa con poca velocidad apunta a dinamica/contactos.

No se modificaron fuerzas, recompensas, modelos ni YAML en este diagnostico. Antes de invertir mas entrenamiento, medir esa separacion. Mas pasos pueden mejorar una politica incompleta, pero no garantizan corregir una estrategia aprendida ni la baja autoridad vertical. El ultimo checkpoint numerado disponible es 95196, frente al presupuesto de 300000 del YAML guardado; el numero por si solo no indica calidad.
