# Hueso trasero de MBodyVisual

Fuera de Play, mantener Body Bone = Bone.004 y asignar Bone.012 a Rear Bone.

El hueso trasero solo se inclina suavemente al subir y bajar. Tiene eje local, limites arriba/abajo, sensibilidad, respuesta e inversion de pitch. No tiene giro lateral, brazada, desfase ni animacion de apoyo en el piso. Al detener el movimiento vertical vuelve suavemente a su pose original; al desactivar el componente se restaura esa pose.

Bone.012 no debe estar simultaneamente en el array Bones de MTailVisual. Sus huesos hijos pueden seguir alli. La referencia trasera es opcional y debe asignarse antes de Play.

Cambio solo visual: no requiere reentrenar. Compilacion comprobada; aspecto final pendiente de revisar en Unity.
