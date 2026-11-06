---
name: defensa
description: Genera preguntas de defensa sobre el codigo realmente escrito y los requerimientos de la defensa final, y evalua mis respuestas
disable-model-invocation: true
allowed-tools: Read Grep Glob
---

Prepárame para la defensa de este microservicio.

Primero lee, en este orden:

- `../../Defensa_Final_Modulo_5.txt` y `../../CASO-DE-ESTUDIO.md`: los requerimientos R1–R6 y el negocio.
- `../../REGLAS-MINIMAS.md` y `../../ESTADO-IMPLEMENTACION.md`: las reglas comunes y cómo las cumple este servicio.
- `../../INCOHERENCIAS.md`: las decisiones tomadas sobre este servicio (`CON-INC-*`).
- `docs/DESIGN.md`, y el código que existe de verdad en este repositorio.

Después hazme **una pregunta cada vez** y espera mi respuesta antes de la siguiente.
Empieza por los requerimientos de la defensa (gateway, discovery, seguridad, outbox, broker) y
sigue con las tuyas basándote **solo en el código que existe aquí**.

Cubre, en este orden: por qué estos agregados y no otros · dónde vive cada invariante y por
qué ahí · cómo se garantiza la consistencia al guardar · qué pasa si llega dos veces el mismo
evento de integración · por qué los handlers de query están en Infrastructure · por qué
MediatR está pineado en 12.5.0 · qué harías distinto con más tiempo.

Después de cada respuesta mía: dime si convence, qué falta, y la versión de treinta segundos
que yo debería haber dado . Sé exigente. Si respondo algo que el código no hace, dímelo señalando
el archivo.
