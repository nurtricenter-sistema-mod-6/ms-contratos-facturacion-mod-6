---
name: defensa
description: Genera preguntas de defensa sobre el código realmente escrito de este microservicio y evalúa mis respuestas
disable-model-invocation: true
allowed-tools: Read Grep Glob
---

Prepárame para la defensa de este microservicio.

Primero lee, en este orden:

- `CLAUDE.md`: qué es el servicio y las reglas comunes del sistema que cumple.
- `docs/DESIGN.md`: el diseño, en especial §5–§6 (modelo e invariantes), §9 y §21 (integración:
  broker, Outbox, Inbox, saga, Gateway, Consul, JWT) y §18–§19 (decisiones y desviaciones).
- El código que existe de verdad en este repositorio.

Después hazme **una pregunta cada vez** y espera mi respuesta antes de la siguiente.
Empieza por la integración con el sistema (gateway, discovery, seguridad, outbox, broker) y
sigue con las tuyas basándote **solo en el código que existe aquí**.

Cubre, en este orden: por qué estos agregados y no otros · dónde vive cada invariante y por
qué ahí · cómo se garantiza la consistencia al guardar · qué pasa si llega dos veces el mismo
evento de integración · cómo funciona la saga de contratación de catering · por qué los
handlers de query están en Infrastructure · por qué MediatR está pineado en 12.5.0 · qué
harías distinto con más tiempo.

Después de cada respuesta mía: dime si convence, qué falta, y la versión de treinta segundos
que yo debería haber dado. Sé exigente. Si respondo algo que el código no hace, dímelo señalando
el archivo.
