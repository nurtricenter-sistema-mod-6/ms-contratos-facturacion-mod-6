# ms-contratos-facturacion — Diseño

**Bounded Context:** BC3 — Contratos y Facturación · **Subdominio:** Genérico · **Puerto host:** 5030
**Stack:** .NET 10 (C# 13), EF Core 10, PostgreSQL 16 (`contratos_db`), MediatR 12.5.0, `Joseco.DDD.Core` 1.0.2
**Prefijo de invariantes:** `C` · **Aggregate Roots:** `ServicioCatalogo`, `Contrato`, `Factura`, `ControlAdicional`
Este documento es la especificación de `ms-contratos-facturacion` **tal como está hoy**. Las reglas comunes del sistema (`G, A, D, M, S, H, K`, citadas aquí por su código) están resumidas en `CLAUDE.md` y mandan sobre este documento; los contratos de los eventos son los del catálogo de eventos del sistema (§5 y §5.1). El negocio (`RN-xx`, `HU-xx`) es el del caso de estudio. Las contradicciones se registran con la skill `/incoherencia` (protocolo en `CLAUDE.md`).

Donde el código se aparta de este documento, la desviación está registrada en §19; el código es la verdad (G3) y se corrige uno de los dos.

---

## Índice

| § | Contenido |
|---|---|
| [1](#1-propósito) | Propósito |
| [2](#2-ubicación-en-el-sistema) | Ubicación en el sistema |
| [3](#3-lenguaje-ubicuo) | Lenguaje ubicuo |
| [4](#4-historias-de-usuario) | Historias de usuario |
| [5](#5-modelo-de-dominio) | Modelo de dominio |
| [6](#6-invariantes) | Invariantes |
| [7](#7-máquinas-de-estado) | Máquinas de estado |
| [8](#8-eventos-de-dominio-y-políticas) | Eventos de dominio y políticas |
| [9](#9-integración-con-otros-contextos) | Integración con otros contextos |
| [10](#10-diseño-cqrs) | Diseño CQRS |
| [11](#11-api-rest) | API REST |
| [12](#12-flujos-principales) | Flujos principales |
| [13](#13-catálogo-de-errores) | Catálogo de errores |
| [14](#14-persistencia) | Persistencia |
| [15](#15-plan-de-pruebas) | Plan de pruebas |
| [16](#16-trazabilidad) | Trazabilidad |
| [17](#17-guía-de-ejecución) | Guía de ejecución |
| [18](#18-decisiones-de-diseño) | Decisiones de diseño |
| [19](#19-desviaciones-conocidas) | Desviaciones conocidas |
| [20](#20-fuera-de-alcance) | Fuera de alcance |
| [21](#21-integración-del-módulo-5) | Integración del Módulo 5 (RabbitMQ, Outbox, Gateway, Consul, JWT) |

---

## 1. Propósito

BC3 es el **contexto que habilita a los demás**. Ningún servicio de Nur-Tricenter se presta sin contratarse aquí, y cada contratación desbloquea el siguiente eslabón de la cadena del caso de estudio: la contratación de `EVALUACION` habilita la consulta inicial en BC1, la de `ASESORAMIENTO` habilita la elaboración del plan en BC2, y la de `CATERING` crea el calendario de entregas en BC4.

La frase del caso de estudio que gobierna todo el contexto es literal:

> «Cada servicio tiene un costo definido el cual es facturado al momento de la contratación. Los controles se cobran a parte si es que no se contrató servicio de catering.»

De ahí salen las dos reglas estructurales del microservicio: **factura en el mismo acto que el contrato** (RN-05, invariante C5) y **control adicional cobrable solo sin catering vigente** (RN-06, invariante C7).

**Por qué es un bounded context propio.** Contratar, tasar, facturar y cobrar tienen un lenguaje que no aparece en ningún otro contexto —catálogo, precio vigente, vigencia, subtotal, impuesto, origen de factura, control adicional— y un ciclo de vida que no depende del clínico ni del operativo: una factura vive, se paga y se anula sin que nadie mida a un paciente ni prepare una comida. Fusionar la contratación con BC1 obligaría a que el registro de un paciente conociera precios; fusionarla con BC4 obligaría a que el calendario supiera de impuestos. La frontera está donde el caso de estudio la pone: en el acto comercial.

**Subdominio genérico y su consecuencia de diseño.** El mapa de contextos del sistema clasifica BC3 como **genérico**: contratación, facturación y cobro son un problema resuelto por el mercado y no aportan ventaja competitiva. La consecuencia es explícita y se aplica en todo este documento: **patrones simples y estandarizados**, ninguna sofisticación que no exija una regla del enunciado, y comunicación con el resto del sistema **estrictamente por eventos de integración** (catálogo de eventos §5), nunca por acceso a modelos ajenos. Un reemplazo futuro de BC3 por un ERP de terceros es una opción legítima que el diseño no debe bloquear; por eso el microservicio no expone su modelo interno a nadie y todo lo que otros contextos necesitan viaja por los eventos publicados (§9.1).

Esa misma clasificación explica dos ausencias deliberadas frente a BC2 (núcleo): aquí no hay agregados que se coordinen entre sí en un mismo caso de uso más allá del par contrato–factura, y no hay estructuras anidadas de tres niveles con `jsonb` (la regla de estructuras anidadas de §14.4 no aplica en este contexto).

**Responsabilidades**

- Catálogo de los tres servicios de RN-01 con su precio vigente y su estado activo/inactivo.
- Contratación de los tres servicios, con emisión de la factura en el mismo commit (RN-05) y copia del precio del catálogo (RN-26).
- Derivación de la vigencia del catering a partir del plan alimenticio activo replicado (RN-01b).
- Cálculo del total de la factura —subtotal más impuesto configurable— y registro del pago al contado (RN-25, RN-18).
- Generación y cobro de controles adicionales para pacientes sin catering vigente (RN-06).
- Publicación de `servicio.contratado`, `factura.emitida` y los eventos del ciclo del contrato (§9.1), con los contratos del catálogo de eventos.
- Custodia del Value Object `Money` y de la validación de moneda contra la lista cerrada `{ BOB, USD }` (C18): **este es el único microservicio del sistema que maneja montos**.

**Lo que no hace**

- No conoce el detalle clínico del paciente: mantiene la réplica mínima `PacienteConocido` alimentada por eventos (§9.4).
- No elabora planes alimenticios ni decide su duración: la **recibe** de BC2 (RN-01b).
- No gestiona calendarios, producción ni entregas.
- No procesa pagos electrónicos: **registra que el pago ocurrió**, no lo ejecuta.
- No emite notas de crédito ni factura electrónicamente ante la administración tributaria.

### 1.1 Tabla de identidad

| Atributo | Valor |
|---|---|
| Bounded Context | BC3 — Contratos y Facturación |
| Microservicio | `ms-contratos-facturacion` |
| Subdominio | Genérico |
| Aggregate Roots | `ServicioCatalogo`, `Contrato`, `Factura`, `ControlAdicional` — **cuatro**, el número más alto del sistema |
| Entidad hija | `LineaFactura` (dentro de `Factura`) |
| Read model | `PacienteConocido` (no es agregado, §9.4) |
| Prefijo de invariantes | `C` — C1 … C23 |
| Base de datos | `contratos_db` (PostgreSQL 16) |
| Puerto | 5030 |
| Historias cubiertas | HU-19, HU-20, HU-21, HU-22, HU-23, HU-24 |
| Reglas de las que es responsable | RN-01b, RN-03, RN-05, RN-06, RN-18, RN-20, RN-25, RN-26 y, junto a BC2 y BC4, RN-19 |
| Eventos publicados | `servicio.contratado`, `factura.emitida`, `contrato.cancelado`, `contrato.completado`, `contrato.confirmado`, `contrato.anulado` (§9.1) |
| Eventos consumidos | `paciente.registrado`, `plan_nutricional.creado`, `evaluacion.registrada`, `calendario.creado`, `calendario.rechazado` (§9.2) |
| Solución | `Contratos.slnx` → `Contratos.Domain`, `Contratos.Application`, `Contratos.Infrastructure`, `Contratos.WebApi` + `Contratos.Domain.Tests`, `Contratos.Application.Tests`, `Contratos.IntegrationTests` |
| Arquitectura de referencia | Presentación → Application → Domain, con Infrastructure implementando los puertos (A1, A2): `Domain` referencia solo `Joseco.DDD.Core`; `Application` declara los puertos y no usa el ORM; `Infrastructure` implementa repositorios, `UnitOfWork`, queries, outbox e inbox; `WebApi` compone y expone |

**Cuatro aggregate roots no es una acumulación: es lo que exige el enunciado.** El catálogo tiene un ciclo de vida propio e independiente de cualquier contrato (RN-26); la factura nace de dos orígenes distintos, uno de los cuales no tiene contrato (RN-06); y el control adicional existe precisamente cuando no hay contrato de catering. Las justificaciones completas están en §5.2.

---

## 2. Ubicación en el sistema

| Atributo | Valor |
|---|---|
| BC | BC3 (numeración del sistema) |
| Rol en el context map | Subdominio genérico. Customer/Supplier de BC1, BC2 y BC4 (publica `servicio.contratado`) y Conformist de lo que publican BC1 (`paciente.registrado`, `evaluacion.registrada`) y BC2 (`plan_nutricional.creado`). Orquesta la saga de contratación de catering con BC4 |
| Prefijo en el gateway | `/contratos/**` (el gateway quita el prefijo y reenvía a `/api/...`) |
| Nombre en Consul | `ms-contratos` |
| Puerto | 5030 |

```mermaid
flowchart LR
    BC1["<b>BC1</b><br/>ms-pacientes-evaluacion"]
    BC2["<b>BC2</b><br/>ms-plan-nutricional"]
    BC3["<b>BC3</b><br/>ms-contratos-facturacion<br/><i>contratos_db · 5030</i>"]
    BC4["<b>BC4</b><br/>ms-catering"]
    BC5["<b>BC5</b><br/>ms-produccion-alimentos"]
    BC6["<b>BC6</b><br/>ms-logistica-entrega"]
    EXT["Consumidor externo<br/><i>notificación / facturación electrónica</i>"]

    BC1 -->|"paciente.registrado<br/>evaluacion.registrada"| BC3
    BC2 -->|"plan_nutricional.creado"| BC3
    BC4 -->|"calendario.creado<br/>calendario.rechazado"| BC3

    BC3 -.->|"servicio.contratado<br/>solo registra"| BC1
    BC3 -->|"servicio.contratado<br/>contrato.cancelado · completado · anulado"| BC4
    BC3 -->|"servicio.contratado · contrato.anulado"| BC5
    BC3 -->|"contrato.cancelado"| BC6
    BC3 -->|"servicio.contratado · contrato.cancelado"| BC2
    BC3 -.->|"factura.emitida · contrato.confirmado<br/>informativos"| EXT

    classDef bc3 fill:#1f4e5f,stroke:#0d2b35,color:#fff,font-weight:bold
    classDef otro fill:#8ab0b5,stroke:#0d2b35,color:#12333d
    classDef ext fill:#c9c2ae,stroke:#8a7f66,color:#2b2b2b,stroke-dasharray: 5 5
    class BC3 bc3
    class BC1,BC2,BC4,BC5,BC6 otro
    class EXT ext
```

Qué consume cada vecino lo fija la columna «con efecto» del catálogo de eventos (§5). La lista de arriba es la de este servicio: publica **seis** eventos de integración y consume **cinco**.

### 2.1 Dependencias entrantes

| Evento | Origen | Qué habilita en BC3 | Invariante que lo usa |
|---|---|---|---|
| `paciente.registrado` | BC1 | Sin la réplica no se puede contratar. Aporta `nombre` y `nroIdentificacion`, que después viajan en `servicio.contratado` para que BC4 pueda etiquetar paquetes sin consultar a BC1 (RN-12) | C1, C16 |
| `plan_nutricional.creado` | BC2 | Habilita contratar catering **y aporta la vigencia que el catering hereda**: `fecha_inicio` y `duracion_dias` (RN-01b) | C2, C4 |
| `evaluacion.registrada` | BC1 | Dispara la política de control adicional cobrable (RN-06) | C7, C10 |
| `calendario.creado` | BC4 | Confirma el catering pendiente: lo factura y lo pasa a `ACTIVO` | C5, C23 |
| `calendario.rechazado` | BC4 | Anula el catering pendiente | C23 |

### 2.2 Dependencias salientes

| Evento | Destino (con efecto) | Efecto en el destino |
|---|---|---|
| `servicio.contratado` | BC4 (CATERING), BC2 (ASESORAMIENTO), BC5. BC1 solo lo registra | `ASESORAMIENTO` habilita la creación del plan en BC2; `CATERING` crea el calendario de entregas en BC4, que valida por su cuenta RN-19 y RN-24 |
| `contrato.cancelado` | BC4, BC2, BC6. BC1 solo lo registra | Cancela calendario, asesoramiento habilitado y entregas |
| `contrato.completado` | BC4. BC1 solo lo registra | Cierra el calendario del catering vencido |
| `contrato.anulado` | BC4, BC5 | Descarta el calendario o la producción de un catering anulado |
| `factura.emitida`, `contrato.confirmado` | Nadie (informativos, M8) | Constancia para contabilidad externa y la futura app del paciente |

BC3 **no** consume ningún otro evento del catálogo (por ejemplo `plan_nutricional.actualizado`): un cambio en el detalle de días de un plan no altera la vigencia comercial ya contratada ni el precio ya facturado.

### 2.3 Qué pasa si un vecino todavía no existe

Los contratos de los eventos están fijados en el catálogo, así que BC3 se construye y se prueba sin que los demás servicios estén arriba: los eventos entrantes se simulan invocando los manejadores en las pruebas y los salientes quedan en `outbox_messages` hasta que el relay los publica.

| Vecino ausente | Consecuencia | Cómo se manifiesta |
|---|---|---|
| BC1 no ha registrado al paciente | No se puede contratar nada | C1 → `C1_PACIENTE_DESCONOCIDO`, 400 |
| BC2 no ha activado el plan | No se puede contratar catering; sí evaluación y asesoramiento | C2 → `C2_SIN_PLAN_ACTIVO`, 400 |
| BC4 no responde | El catering queda `PENDIENTE_CONFIRMACION` sin factura y a los 10 minutos se anula por `TIMEOUT` | §21.4 |
| Broker caído | Los comandos siguen funcionando: el evento queda en el outbox; `/health` responde 503 | §21.1 |
| Nadie consume `factura.emitida` | Ninguna | §20 |

**La duración del catering no se elige: se deriva del plan activo (RN-01b).** El personal comercial no introduce fechas al contratar catering; se copian de la réplica del plan. Es lo que garantiza que nunca se venda un día de catering sin recetas asignadas, y lo que mantiene alineados el contrato (BC3), el plan (BC2) y el calendario de entregas (BC4), que trabajan los tres sobre las mismas fechas absolutas.

---

## 3. Lenguaje ubicuo

El dominio se escribe **en español**, con estos nombres exactos en clases, métodos, propiedades, eventos y códigos de error. No se traducen ni se abrevian (K1).

### 3.1 Términos del caso de estudio

| Término | Definición |
|---|---|
| **Contratación** | Proceso formal mediante el cual el paciente adquiere uno de los tres servicios de la empresa. |
| **Servicio** | Oferta comercial de la empresa: Evaluación Corporal, Asesoramiento Nutricional o Catering. |
| **Costo** | Precio definido para cada servicio contratado, copiado al contrato en el momento de contratar (RN-26). |
| **Factura** | Documento que registra los servicios y montos, emitido al momento de la contratación (RN-05). Estados: `EMITIDA / PAGADA / ANULADA`. |
| **Control Adicional** | Evaluación de seguimiento cobrada por separado cuando el paciente no tiene catering activo (RN-06). |
| **Pago** | Registro del abono realizado por el paciente al momento de la contratación; único, al contado. |
| **Vigencia** | Par de fechas inicio/fin que delimita un contrato; en el catering se deriva del plan activo (RN-01b). |

### 3.2 Términos internos de este microservicio

| Término | Clase / concepto | Definición |
|---|---|---|
| **Servicio del Catálogo** | `ServicioCatalogo` | Uno de los tres servicios ofrecidos, con su precio vigente y su estado activo/inactivo en el catálogo comercial. Es un agregado, no una tabla de parámetros. |
| **Servicio contratado** | `Servicio` (VO) | Fotografía del servicio en el instante de contratar: tipo, nombre y precio. Inmutable por construcción (RN-26). |
| **Precio vigente** | `ServicioCatalogo.PrecioVigente` | El precio que hoy tiene el catálogo. Cambiarlo **no** toca ningún contrato ya emitido. |
| **Línea de factura** | `LineaFactura` | Concepto facturado con cantidad y precio unitario. Su `Subtotal` siempre se calcula, nunca se recibe ni se persiste. |
| **Subtotal / Impuesto / Total** | `Factura` | Los tres importes de la factura. Los tres se **calculan** dentro del agregado (RN-25). |
| **Tasa de impuesto** | `FacturacionOptions.PorcentajeImpuesto` | Porcentaje configurable aplicado al subtotal, **13 por defecto** (RN-25). Vive en configuración, nunca en el dominio. |
| **Origen de la factura** | `OrigenFactura` | Qué generó la factura: una `CONTRATACION` o un `CONTROL_ADICIONAL`. Determina qué significa `ReferenciaId`. |
| **Referencia de la factura** | `Factura.ReferenciaId` | `Guid` crudo que apunta al `ContratoId` o al `ControlId` según `Origen`. |
| **Estado derivado** | `Contrato.EstadoDerivado(hoy)` | Estado que se **calcula** con la fecha: `CANCELADO` si lo está, `COMPLETADO` si la vigencia pasó, `ACTIVO` en otro caso. |
| **Cierre diario** | `Contrato.Completar(hoy)` | Materialización de `COMPLETADO` en la columna `estado`. La ejecuta el proceso programado una vez por día de La Paz y, como red de seguridad, la recontratación del mismo servicio para el mismo paciente. |
| **Saga de contratación de catering** | `Contrato.ContratarCatering` / `Confirmar` / `Anular` | El catering nace `PENDIENTE_CONFIRMACION`; BC4 lo confirma (`calendario.creado`) o lo rechaza (`calendario.rechazado`), y sin respuesta en 10 minutos se anula por `TIMEOUT` (saga, §21.4). |
| **Paciente conocido** | `PacienteConocido` | Réplica local de solo lectura con lo mínimo que BC3 necesita del paciente: identidad y vigencia de su plan activo. **No es un agregado.** |
| **Catering vigente** | `IContratoRepository.TieneCateringVigenteEnAsync` | Pregunta binaria: ¿el paciente tiene un contrato de catering `ACTIVO` cuya vigencia cubre esa fecha? Es el eje de RN-06. |

### 3.3 Términos que se confunden entre sí

| Par | Diferencia | Consecuencia de confundirlos |
|---|---|---|
| `ServicioCatalogo` (agregado) vs `Servicio` (VO) | El primero es el artículo del catálogo, mutable en su precio. El segundo es la **copia congelada** dentro de un contrato. | Referenciar el agregado desde el contrato haría que un cambio de precio alterara retroactivamente facturas ya emitidas: RN-26 rota. |
| `PrecioVigente` vs `Servicio.Precio` | El primero es «cuánto cuesta hoy». El segundo, «cuánto costó cuando este paciente contrató». | El mismo error que arriba, visto desde el otro lado. |
| `Subtotal` vs `Total` | `Subtotal` es la suma de las líneas; `Total` incluye el impuesto. El evento `FacturaEmitida` transporta **siempre el Total** (catálogo de eventos). | Publicar el subtotal como `monto` haría que cualquier consumidor externo cobrara de menos. |
| `Contrato.Estado` (columna) vs `EstadoDerivado(hoy)` | La columna puede decir `ACTIVO` en un contrato cuya vigencia ya venció. El derivado nunca miente. | Un informe financiero (HU-23) que lea la columna contaría como activos contratos ya terminados. |
| `EstadoContrato.COMPLETADO` vs `EstadoContrato.CANCELADO` | `COMPLETADO` es el paso del tiempo; `CANCELADO` es una decisión. | `CANCELADO` no se puede derivar: si se derivara, cancelar no tendría efecto persistente. |
| `Pago` (VO del contrato) vs `EstadoFactura.PAGADA` | El `Pago` es el registro del acto de cobro; `PAGADA` es el estado del documento. Cambian juntos, en el mismo commit. | Marcar la factura sin registrar el pago deja el cobro sin trazabilidad; lo contrario deja el documento sin saldar. |
| **Control Adicional** vs **Evaluación Quincenal** | El primero se cobra (no hay catering); la segunda está incluida en el precio del catering (RN-06). | Cobrar una quincenal es facturar dos veces el mismo servicio. |

---

## 4. Historias de usuario

Cobertura según el caso de estudio: a `ms-contratos-facturacion` le corresponden **HU-19 a HU-24**, ni una más ni una menos. Los códigos no se renumeran ni se reutilizan.

| HU | Descripción | Endpoint o caso de uso que la implementa | Estado | Invariantes que toca |
|---|---|---|---|---|
| **HU-19** | Como administrador, quiero registrar la contratación de un servicio para un paciente y generar automáticamente su factura. | `POST /api/contratos` → `ContratarServicioCommand`. Soporte: `POST /api/contratos/{id}/pago` y `POST /api/contratos/{id}/cancelar`. | Implementada | C1, C2, C3, C4, C5, C9, C11, C12, C15, C17, C18, C19 |
| **HU-20** | Como administrador, quiero gestionar el catálogo de servicios y sus precios para mantenerlos actualizados. | `POST /api/servicios`, `PUT /api/servicios/{id}/precio`, `DELETE /api/servicios/{id}`, `GET /api/servicios` → `CrearServicioCatalogoCommand`, `ActualizarPrecioCommand`, `DesactivarServicioCommand`, `GetServiciosQuery`. | Implementada | C15, C18 |
| **HU-21** | Como paciente, quiero consultar mis facturas emitidas para llevar un registro de mis gastos. | `GET /api/pacientes/{pacienteId}/facturas` → `GetFacturasByPacienteQuery`. | Implementada | — (lectura pura) |
| **HU-22** | Como administrador, quiero registrar el pago de un control de seguimiento para pacientes sin catering. | `POST /api/controles/{id}/pago` → `RegistrarPagoControlCommand`. Soporte: `GET /api/pacientes/{pacienteId}/controles`. | Implementada | C6, C21 |
| **HU-23** | Como administrador, quiero consultar el listado de contratos activos por período para análisis financiero. | `GET /api/contratos?desde=&hasta=&estado=` → `GetContratosQuery`, que filtra por **estado derivado**. | Implementada | — (usa `EstadoDerivado`, §5.7) |
| **HU-24** | Como sistema, quiero generar automáticamente el cobro de controles adicionales cuando un nutricionista programa una evaluación a un paciente sin catering. | Evento `evaluacion.registrada` (bus) → `EvaluacionRegistradaManejador` → `ProcesarEvaluacionRegistradaCommand`. | Implementada | C7, C10, C11, C21 |

**HU-22 y HU-24 son las dos mitades de la misma frase del caso de estudio.** HU-24 *genera* el cobro cuando llega `EvaluacionRegistrada` y el paciente no tiene catering vigente; HU-22 lo *cobra* cuando el paciente paga en mostrador. Ninguna de las dos existe si el paciente tiene catering vigente: en ese caso las evaluaciones quincenales están incluidas en el precio del catering (RN-06) y no hay nada que facturar.

**Ninguna historia de BC3 está fuera de alcance.** Las dos historias del sistema marcadas fuera de alcance (HU-12 y HU-43, notificaciones) pertenecen a BC1 y BC6. BC3 contribuye a habilitarlas publicando `FacturaEmitida` con su contrato definitivo, listo para que un consumidor externo lo tome; ese evento y su ausencia de consumidor están documentados en §9.1 y §20.

---

## 5. Modelo de dominio

### 5.1 Diagrama de clases

```mermaid
classDiagram
    direction LR

    class ServicioCatalogo {
        <<Aggregate Root>>
        +ServicioCatalogoId ServicioId
        +TipoServicio Tipo
        +string Nombre
        +Money PrecioVigente
        +bool Activo
        +Crear(tipo, nombre, precio)$ ServicioCatalogo
        +ActualizarPrecio(nuevoPrecio) void
        +Desactivar() void
        +ObtenerServicioParaContrato() Servicio
    }

    class Contrato {
        <<Aggregate Root>>
        +ContratoId ContratoId
        +PacienteId PacienteId
        +Servicio Servicio
        +DateOnly FechaContratacion
        +Vigencia Vigencia
        +EstadoContrato Estado
        +FacturaId? FacturaId
        +Pago? Pago
        +Contratar(contratoId, pacienteId, servicio, vigencia, facturaId, hoy)$ Contrato
        +ContratarCatering(contratoId, pacienteId, servicio, vigencia, hoy)$ Contrato
        +Confirmar(facturaId) void
        +Anular(motivo, descripcion) void
        +RegistrarPago(pago) void
        +Cancelar() void
        +Completar(hoy) void
        +EstaVigente(hoy) bool
        +EsCatering() bool
        +EstadoDerivado(hoy) EstadoContrato
    }

    class Factura {
        <<Aggregate Root>>
        +FacturaId FacturaId
        +PacienteId PacienteId
        +OrigenFactura Origen
        +Guid ReferenciaId
        +DateOnly Fecha
        +IReadOnlyCollection~LineaFactura~ Lineas
        +Money Subtotal
        +Money Impuesto
        +Money Total
        +EstadoFactura Estado
        +Emitir(pacienteId, origen, referenciaId, detalles, pctImpuesto, fecha)$ Factura
        +MarcarPagada() void
        +Anular() void
    }

    class LineaFactura {
        <<Entity>>
        +LineaFacturaId LineaId
        +string Concepto
        +int Cantidad
        +Money PrecioUnitario
        +Money Subtotal
    }

    class ControlAdicional {
        <<Aggregate Root>>
        +ControlId ControlId
        +PacienteId PacienteId
        +EvaluacionId EvaluacionId
        +DateOnly Fecha
        +Money Cobro
        +FacturaId FacturaId
        +bool Pagado
        +Generar(controlId, pacienteId, evaluacionId, fecha, cobro, facturaId)$ ControlAdicional
        +MarcarPagado() void
    }

    class Servicio {
        <<Value Object>>
        +TipoServicio Tipo
        +string Nombre
        +Money Precio
        +Clonar() Servicio
    }

    class Vigencia {
        <<Value Object>>
        +DateOnly FechaInicio
        +DateOnly FechaFin
        +int DuracionDias
        +Desde(fechaInicio, duracionDias)$ Vigencia
        +EstaVigenteEn(fecha) bool
        +Clonar() Vigencia
    }

    class Money {
        <<Value Object>>
        +decimal Monto
        +string Moneda
        +Crear(monto, moneda)$ Money
        +Sumar(otro) Money
        +PorPorcentaje(pct) Money
        +Cero(moneda)$ Money
        +Clonar() Money
    }

    class Pago {
        <<Value Object>>
        +DateOnly Fecha
        +Money Monto
        +string Referencia
        +Clonar() Pago
    }

    class PacienteConocido {
        <<Read Model>>
        +PacienteId PacienteId
        +string Nombre
        +string NroIdentificacion
        +Guid PlanId
        +bool TienePlanActivo
        +DateOnly PlanFechaInicio
        +int PlanDuracionDias
    }

    class ServicioContratado {
        <<Domain Event>>
        +ContratoId ContratoId
        +PacienteId PacienteId
        +TipoServicio TipoServicio
        +int DuracionDias
        +DateOnly FechaInicio
    }

    class FacturaEmitida {
        <<Domain Event>>
        +FacturaId FacturaId
        +PacienteId PacienteId
        +OrigenFactura Origen
        +Guid ReferenciaId
        +Money Total
        +DateOnly Fecha
    }

    class ControlAdicionalGenerado {
        <<Domain Event>>
        +ControlId ControlId
        +PacienteId PacienteId
        +EvaluacionId EvaluacionId
        +Money Cobro
    }

    class TipoServicio {
        <<Enumeration>>
        EVALUACION
        ASESORAMIENTO
        CATERING
    }

    class EstadoContrato {
        <<Enumeration>>
        PENDIENTE_CONFIRMACION
        ACTIVO
        COMPLETADO
        CANCELADO
        ANULADO
    }

    class MotivoAnulacion {
        <<Enumeration>>
        CALENDARIO_RECHAZADO
        TIMEOUT
    }

    class EstadoFactura {
        <<Enumeration>>
        EMITIDA
        PAGADA
        ANULADA
    }

    class OrigenFactura {
        <<Enumeration>>
        CONTRATACION
        CONTROL_ADICIONAL
    }

    class Moneda {
        <<Lista cerrada en Money>>
        BOB
        USD
    }

    ServicioCatalogo "1" *-- "1" Money : PrecioVigente
    ServicioCatalogo "1" ..> "1" TipoServicio : tipifica
    ServicioCatalogo "1" ..> "0..*" Servicio : produce copia congelada

    Contrato "1" *-- "1" Servicio : Servicio
    Contrato "1" *-- "1" Vigencia : Vigencia
    Contrato "1" *-- "0..1" Pago : Pago
    Contrato "1" ..> "1" EstadoContrato : estado
    Contrato "1" ..> "0..1" Factura : FacturaId
    Contrato "1" ..> "1" MotivoAnulacion : al anular
    Contrato "1" ..> "0..*" ServicioContratado : emite

    Factura "1" *-- "1..*" LineaFactura : Lineas
    Factura "1" *-- "3" Money : Subtotal Impuesto Total
    Factura "1" ..> "1" EstadoFactura : estado
    Factura "1" ..> "1" OrigenFactura : origen
    Factura "1" ..> "0..*" FacturaEmitida : emite

    LineaFactura "1" *-- "1" Money : PrecioUnitario

    ControlAdicional "1" *-- "1" Money : Cobro
    ControlAdicional "1" ..> "1" Factura : FacturaId
    ControlAdicional "1" ..> "0..*" ControlAdicionalGenerado : emite

    Servicio "1" *-- "1" Money : Precio
    Pago "1" *-- "1" Money : Monto
    Money "1" ..> "1" Moneda : valida contra lista cerrada

    PacienteConocido "1" ..> "0..*" Contrato : habilita
```

**Cómo leer el diagrama con cuatro raíces.** Las tres columnas se leen de izquierda a derecha en el orden en que ocurren: `ServicioCatalogo` fija el precio, `Contrato` lo copia, `Factura` lo cobra; `ControlAdicional` es la cuarta raíz y entra por abajo, cuando no hay contrato de catering. El rombo lleno (`*--`) marca **composición dentro del límite del agregado**: lo que cuelga de él vive y muere con su raíz. La flecha punteada (`..>`) marca **referencia por identificador o dependencia de tipo**: nunca una relación de objetos entre agregados. `Contrato ..> Factura` es exactamente eso: un `FacturaId`, no una instancia.

### 5.2 Límites de los agregados

**`ServicioCatalogo` — el catálogo comercial.** Es raíz porque tiene un ciclo de vida propio, independiente de cualquier contratación: se crea, cambia de precio muchas veces y se desactiva sin que ningún contrato lo sepa. Dentro de sus límites vive solo su `Money PrecioVigente`. Su único método de salida hacia el resto del dominio es `ObtenerServicioParaContrato()`, que devuelve un `Servicio` con el precio **clonado**: el límite del agregado se cruza con una copia, nunca con una referencia compartida.

**`Contrato` — el acuerdo por un servicio.** Es raíz porque es la unidad sobre la que se evalúan RN-19 (un catering activo por paciente) y RN-20 (no hay renovación automática). Dentro de sus límites viven el `Servicio` copiado, la `Vigencia` y el `Pago` opcional. Fuera quedan la factura (referenciada por `FacturaId`) y el paciente (referenciado por `PacienteId`).

**`Factura` — el documento monetario.** Es raíz por tres razones, en orden de peso:

1. **Tiene dos orígenes distintos.** Una factura nace de una `CONTRATACION` o de un `CONTROL_ADICIONAL` (`OrigenFactura`). El control adicional existe **precisamente cuando no hay contrato de catering vigente** (RN-06): si `Factura` viviera dentro de `Contrato`, no habría agregado al que colgar la factura de un control. La forma del modelo la dicta el caso de estudio, no la comodidad del mapeo.
2. **Tiene su propio ciclo de vida.** `EMITIDA → PAGADA | ANULADA` (RN-18) es independiente del ciclo del contrato: un contrato `CANCELADO` puede tener una factura que sigue `PAGADA` (C8).
3. **Límite transaccional correcto.** El invariante que hay que proteger de forma atómica es «el total cuadra con las líneas» (C11), y ese vive completo dentro de `Factura`. Meterla en `Contrato` agrandaría el agregado sin proteger ninguna invariante adicional.

Dentro de sus límites viven la colección `LineaFactura` y los tres `Money` calculados.

**`ControlAdicional` — la evaluación cobrada aparte.** Es raíz por la misma razón que hace posible su existencia: aparece **cuando no hay contrato de catering**, de modo que no hay agregado padre al que pertenecer. Guarda la `EvaluacionId` que lo originó —que además es su clave de idempotencia (§9.3)—, el cobro, el `FacturaId` de su factura y si fue pagado.

#### Los dos pares que parecen un solo agregado y no lo son

**`Contrato` + `Factura`.** Parecen uno porque RN-05 exige que nazcan juntos y porque hoy toda factura de contratación tiene exactamente una línea con el servicio contratado. No lo son por la razón 1 de arriba: el otro origen de factura no tiene contrato. Lo que sí comparten es el **límite transaccional**, y esa es una decisión deliberada, registrada en §18: `ContratarServicioCommandHandler` escribe los dos agregados en un único `SaveChanges`.

```
ContratarServicioCommandHandler
  ├─ factura  = Factura.Emitir(...)                        // primero: el contrato necesita su FacturaId
  ├─ contrato = Contrato.Contratar(..., factura.FacturaId)
  ├─ facturaRepository.AddAsync(factura)
  ├─ contratoRepository.AddAsync(contrato)
  └─ unitOfWork.CommitAsync()                              // un solo SaveChanges → C5
```

Modificar **dos agregados en una transacción** es una excepción consciente a la heurística «un agregado por transacción», tomada porque la regla de negocio (RN-05: «facturado al momento de la contratación») es más fuerte que la heurística de diseño. Lo que sí es eventual —y por eso viaja por eventos— es la reacción de **otros bounded contexts**. La misma decisión aplica al par `ControlAdicional` + `Factura` en la política de HU-24.

**`ControlAdicional` + `Factura`.** Parecen uno porque el control siempre tiene exactamente una factura y nunca más de una. No lo son porque la factura de un control comparte estado, transiciones y consultas con la factura de un contrato: HU-21 devuelve las dos juntas, distinguibles solo por `Origen`. Fusionarlas obligaría a duplicar el ciclo `EMITIDA / PAGADA / ANULADA` en dos sitios.

### 5.3 IDs tipados

Todos son `record` de un solo campo `Guid`, con constructor privado, `New()` para generar y `From(Guid)` para reconstruir. `From` rechaza `Guid.Empty` (C22). Se mapean con `ValueConverter` directo a una columna `uuid` (§14.4).

| ID tipado | Identifica | Se genera en | Se recibe de |
|---|---|---|---|
| `ServicioCatalogoId` | `ServicioCatalogo` | `CrearServicioCatalogoCommandHandler` | — |
| `ContratoId` | `Contrato` | `ContratarServicioCommandHandler`, **antes** de emitir la factura | — |
| `FacturaId` | `Factura` | `Factura.Emitir` | — |
| `LineaFacturaId` | `LineaFactura` (entidad hija) | `LineaFactura` al construirse | — |
| `ControlId` | `ControlAdicional` | `ProcesarEvaluacionRegistradaCommandHandler`, antes de emitir la factura | — |
| `PacienteId` | Paciente (agregado de BC1) | — | `PacienteRegistrado.pacienteId`, cuerpo de las peticiones |
| `EvaluacionId` | Evaluación (agregado de BC1) | — | `EvaluacionRegistrada.evaluacionId` |

**`ContratoId` y `ControlId` se generan antes que su factura, no después.** La factura necesita el `ReferenciaId` en su constructor y el contrato necesita el `FacturaId` en el suyo: sin generar el id de la raíz por adelantado, uno de los dos tendría que admitir un campo mutable, y una referencia entre agregados que se puede reasignar es una referencia que se puede desalinear.

**En consultas LINQ se compara el id tipado completo, nunca su `.Value`** (§14.4). La forma correcta es `entidad.PacienteId == PacienteId.From(guid)`; la forma que rompe en ejecución con «could not be translated» es `entidad.PacienteId.Value == guid`. Este microservicio convierte el `Guid` del comando o de la ruta a su tipo en la **primera línea** del handler o del query handler, y a partir de ahí todas las comparaciones son entre tipos completos.

### 5.4 Value Objects

| VO | Campos | Qué valida | Cómo se mapea |
|---|---|---|---|
| `Money` | `Monto` (decimal), `Moneda` (string) | Monto ≥ 0; **moneda contra la lista cerrada `{ BOB, USD }`** (C18); `Sumar` exige la misma moneda (C18) | **`OwnsOne`: dos columnas `*_monto` y `*_moneda`. Nunca una sola** (§14.4) |
| `Servicio` | `Tipo` (`TipoServicio`), `Nombre`, `Precio` (`Money`) | Nombre obligatorio (C15) | `OwnsOne` con `Money` anidado: cuatro columnas |
| `Vigencia` | `FechaInicio`, `FechaFin`, `DuracionDias` | `DuracionDias > 0`; `FechaFin ≥ FechaInicio`; **`FechaFin = FechaInicio + DuracionDias − 1`** (C17) | `OwnsOne`, tres columnas |
| `Pago` | `Fecha`, `Monto` (`Money`), `Referencia` | Monto > 0; referencia nula se normaliza a cadena vacía (C20) | `OwnsOne` **opcional** con `Money` anidado |
| IDs tipados | `Guid` | `Guid.Empty` prohibido (C22) | `ValueConverter` a una columna |

**`Money` y la lista cerrada de monedas.** `Money` valida su moneda contra la lista cerrada `{ BOB, USD }` y rechaza cualquier otro código al construirse; esta validación vive en BC3, único microservicio que maneja montos. La validación es del **VO**, no del handler: un `Money` mal formado no debe llegar a existir. La comparación es exacta y sensible a mayúsculas: `"bob"` no es `BOB`, porque los códigos de moneda viajan en mayúsculas (§9.3).

```csharp
private static readonly HashSet<string> MonedasValidas = ["BOB", "USD"];

if (monto < 0)
    throw new DomainException(MoneyErrors.MontoNegativo());    // C18_MONEY_MONTO_NEGATIVO
if (string.IsNullOrWhiteSpace(moneda) || !MonedasValidas.Contains(moneda))
    throw new DomainException(MoneyErrors.MonedaInvalida());   // C18_MONEY_MONEDA_INVALIDA
```

`Money` se construye con la factoría `Crear(monto, moneda)` y expone además `Sumar(otro)` —que exige misma moneda—, `PorPorcentaje(pct)` —que redondea a dos decimales con `MidpointRounding.AwayFromZero`—, la factoría `Cero(moneda)` y `Clonar()`.

**`Money` se mapea con `OwnsOne` a dos columnas, jamás a una.** Lo fija la convención de persistencia (§14.4) y aquí es especialmente sensible: una factura es un documento monetario, y un importe sin moneda es un dato corrupto. El mapeo aplica a `ServicioCatalogo.PrecioVigente`, `Servicio.Precio`, `LineaFactura.PrecioUnitario`, `Factura.Subtotal`, `.Impuesto`, `.Total`, `Pago.Monto` y `ControlAdicional.Cobro`: **ocho instancias de `Money` en cinco tablas**.

**Todo VO de varios campos expone `Clonar()` y se clona al cambiar de dueño** (§14.4, regla crítica de owned types). En este microservicio el caso real es el precio, y recorre tres dueños:

```
ServicioCatalogo.PrecioVigente ──Clonar()──> Servicio.Precio ──Clonar()──> LineaFactura.PrecioUnitario
```

Reutilizar la misma instancia de `Money` entre esos tres dueños deja las columnas en `null` para dos de ellos, sin error visible hasta que PostgreSQL rechaza el `NOT NULL`, y **ningún test unitario en memoria lo detecta**. Por eso el clonado es una regla de escritura explícita y no una expectativa: `ObtenerServicioParaContrato()` clona, `Contrato.Contratar`/`ContratarCatering` clonan el `Servicio` que reciben, y `Factura.Emitir` vuelve a clonar el precio de cada `DetalleLinea` al construir la `LineaFactura`.

**`Vigencia` y la aritmética de los bordes.** `FechaFin = FechaInicio + DuracionDias − 1` es la única definición correcta: un catering de 15 días que empieza el 1 termina el 15, no el 16. `Vigencia.Desde(fechaInicio, duracionDias)` es la factoría que se usa siempre; el constructor completo existe para reconstruir desde la base y valida la coherencia de los tres campos. `EstaVigenteEn(fecha)` devuelve verdadero en **ambos bordes**.

### 5.5 Enumeraciones

| Enum | Valores | Propietario | Uso en BC3 |
|---|---|---|---|
| `TipoServicio` | `EVALUACION`, `ASESORAMIENTO`, `CATERING` | **BC3** | Tipifica el catálogo y el contrato; viaja en `ServicioContratado` |
| `OrigenFactura` | `CONTRATACION`, `CONTROL_ADICIONAL` | **BC3** | Desambigua `Factura.ReferenciaId`; viaja en `FacturaEmitida` |
| `EstadoFactura` | `EMITIDA`, `PAGADA`, `ANULADA` | **BC3** (RN-18) | Ciclo de vida de `Factura` |
| `Moneda` | `BOB`, `USD` | **BC3** | Lista cerrada contra la que `Money` valida. Se modela como conjunto cerrado de códigos dentro de `Money`, no como columna propia: lo que se persiste es el código ISO en `*_moneda` |
| `EstadoContrato` | `PENDIENTE_CONFIRMACION`, `ACTIVO`, `COMPLETADO`, `CANCELADO`, `ANULADO` | Local a BC3 | Ciclo de vida de `Contrato` (§7.1). `PENDIENTE_CONFIRMACION` y `ANULADO` solo los usa el catering, por la saga de contratación (saga, §21.4). No aparece en ningún contrato de evento |
| `MotivoAnulacion` | `CALENDARIO_RECHAZADO`, `TIMEOUT` | Local a BC3 | Por qué se anuló un catering pendiente; viaja como `motivoCodigo` en `contrato.anulado` |
| `TipoEvaluacion` | `INICIAL`, `QUINCENAL`, `CONTROL` | BC1 | **Consumido, no modelado.** Llega como campo `tipo` de `EvaluacionRegistrada` y solo se usa en la política de C7 |

Todos viajan **como string en mayúsculas**, nunca como ordinal (§9.3), y se persisten con `HasConversion<string>()`.

**`TipoEvaluacion` no se modela como enum del dominio de BC3 a propósito.** Es vocabulario de BC1: BC3 solo necesita responder «¿es de tipo `CONTROL`?». Declararlo aquí crearía un segundo propietario del mismo enum y obligaría a sincronizar dos listas cada vez que BC1 añada un tipo. La comparación se hace sobre el string entrante, **sin distinguir mayúsculas** (`StringComparison.OrdinalIgnoreCase`): un evento de otro contexto no debe rechazarse por la caja de las letras.

### 5.6 Métodos de negocio

Esta es la tabla que demuestra que el modelo no es anémico: cada agregado y cada VO defiende sus propias reglas, y ninguna regla que un agregado pueda garantizar por sí mismo vive en un handler.

| Método | Qué hace | Invariantes que hace cumplir | Evento que emite |
|---|---|---|---|
| `ServicioCatalogo.Crear(tipo, nombre, precio)` | Crea el artículo del catálogo activo | C15 (nombre obligatorio), C18 vía `Money` | — |
| `ServicioCatalogo.ActualizarPrecio(nuevoPrecio)` | Cambia el precio vigente **sin tocar ningún contrato** | C15 (solo si está activo) | `PrecioActualizado` |
| `ServicioCatalogo.Desactivar()` | Marca el artículo como no contratable. Idempotente | — | — |
| `ServicioCatalogo.ObtenerServicioParaContrato()` | Devuelve un `Servicio` con el precio **clonado** | C15 (RN-26: la copia es lo que congela el precio) | — |
| `Contrato.Contratar(contratoId, pacienteId, servicio, vigencia, facturaId, hoy)` | Crea el contrato `ACTIVO` de `EVALUACION` o `ASESORAMIENTO` con su servicio copiado, su vigencia y su factura | C5 (nace con `FacturaId`), C23 (rechaza `CATERING`), C17 vía `Vigencia` | `ServicioContratado` |
| `Contrato.ContratarCatering(contratoId, pacienteId, servicio, vigencia, hoy)` | Crea el contrato de catering en `PENDIENTE_CONFIRMACION` y **sin factura** | **C4** (15 o 30 días), C23 (solo `CATERING`), C17 vía `Vigencia` | `ServicioContratado` |
| `Contrato.Confirmar(facturaId)` | Recibe la factura emitida al confirmarse el calendario y pasa a `ACTIVO` | C23 (solo desde `PENDIENTE_CONFIRMACION`) | `ContratoConfirmado` |
| `Contrato.Anular(motivo, descripcion)` | Compensación de la saga: pasa a `ANULADO`, sin factura que anular | C23 (solo desde `PENDIENTE_CONFIRMACION`) | `ContratoAnulado` |
| `Contrato.RegistrarPago(pago)` | Registra el cobro único | C13 (un solo pago), C14 (solo si `ACTIVO`) | `PagoRegistrado` |
| `Contrato.Cancelar()` | Pasa a `CANCELADO` | C14 (solo desde `ACTIVO`) | `ContratoCancelado` |
| `Contrato.Completar(hoy)` | Materializa `COMPLETADO` cuando la vigencia venció. Lo invoca el proceso diario y, como red de seguridad, la recontratación | C12 (solo si `ACTIVO` y vencido) | `ContratoCompletado` |
| `Contrato.EstadoDerivado(hoy)` | Calcula el estado real sin escribir: solo `ACTIVO` se deriva por fecha; los demás estados se leen tal cual | — (consulta pura) | — |
| `Contrato.EstaVigente(hoy)` | `ACTIVO` **y** dentro de la vigencia | — | — |
| `Contrato.EsCatering()` | Discrimina el tipo de servicio | — | — |
| `Factura.Emitir(pacienteId, origen, referenciaId, detalles, pctImpuesto, fecha)` | **Calcula** subtotal, impuesto y total, y emite el documento con la fecha de negocio recibida (D7: «hoy» en `America/La_Paz`) | **C11** (nunca recibe importes), C18 vía `Money` | `FacturaEmitida` |
| `Factura.MarcarPagada()` | `EMITIDA → PAGADA` | C6 | — |
| `Factura.Anular()` | `EMITIDA → ANULADA` | C6 | — |
| `ControlAdicional.Generar(controlId, pacienteId, evaluacionId, fecha, cobro, facturaId)` | Crea el control sin pagar | C21 (cobro > 0) | `ControlAdicionalGenerado` |
| `ControlAdicional.MarcarPagado()` | Marca el cobro efectuado | C21 (una sola vez) | — |
| `Money.Sumar(otro)` | Suma dos importes | C18 (misma moneda) | — |
| `Money.PorPorcentaje(pct)` | Calcula un porcentaje redondeado a 2 decimales | C18 | — |
| `Money.Clonar()` | Copia profunda para cambiar de dueño | Convención de owned types (§14.4) | — |
| `Vigencia.Desde(fechaInicio, duracionDias)` | Construye la vigencia derivando `FechaFin` | C17 | — |
| `Vigencia.EstaVigenteEn(fecha)` | Pregunta de pertenencia, bordes incluidos | — | — |
| `LineaFactura.Subtotal` (propiedad calculada) | `Cantidad × PrecioUnitario` | C19 (nunca se recibe ni se persiste) | — |

**Las tres piezas donde se concentra el comportamiento.** `Factura.Emitir` es el corazón de RN-25: recibe **líneas y porcentaje**, y devuelve un documento con tres importes que nadie de fuera pudo elegir. `ServicioCatalogo.ObtenerServicioParaContrato` es el corazón de RN-26: la única puerta por la que un precio sale del catálogo, y sale clonado. `Vigencia.Desde` es el corazón de RN-01b junto con el handler: el agregado no sabe de dónde vienen las fechas, pero garantiza que el rango sea coherente con la duración.

**El «hoy» lo calcula la capa de aplicación con un reloj inyectable y se pasa al dominio como parámetro (D7).** Los handlers obtienen `ZonaNegocio.Hoy(TimeProvider)` (zona `America/La_Paz`) y lo pasan a `Contrato.Contratar`/`ContratarCatering` (`FechaContratacion`), a `Factura.Emitir` (`Fecha`), a `Completar(hoy)`, `EstadoDerivado(hoy)` y `EstaVigente(hoy)`; `Vigencia.EstaVigenteEn(fecha)` recibe la fecha explícitamente. El dominio nunca llama a `DateTime.Now` ni a `DateTime.UtcNow`: toda la lógica temporal es fijable en un test con un reloj fijo, sin inyectar un reloj en cada agregado.

### 5.7 Decisiones de modelado que se prestan a discusión

**«¿Por qué `LineaFactura` es una entidad y no un Value Object?»** Porque la convención de colecciones (§14.4) mapea `Factura.Lineas` con `HasMany(typeof(LineaFactura), "_lineas")` más `Ignore` de la propiedad pública, y ese mapeo exige un tipo entidad con clave propia. Modelarla como entidad con `LineaFacturaId` generado por el cliente también permite referenciar una línea concreta en el futuro —descuentos, notas de crédito— sin rehacer el mapeo. La alternativa, `OwnsMany` con clave sombra `int` autogenerada, contradice además `ValueGeneratedNever()` (§14.4).

**«Hoy toda factura tiene una sola línea. ¿Por qué modelar una colección?»** Porque C11 se enuncia sobre la **suma de las líneas**, no sobre un importe único: el invariante que hay que proteger es «el total cuadra con lo facturado», y con un solo campo no hay nada que cuadrar. Un documento fiscal es multilínea por naturaleza, y una futura contratación de dos servicios en un mismo acto no cambiaría el dominio.

**«¿Por qué `Factura.ReferenciaId` es un `Guid` crudo y no un ID tipado?»** Porque es un `ContratoId` **o** un `ControlId` según `Origen`, y no existe un tipo único que capture ambos sin acoplar `Factura` a los dos agregados. La alternativa —dos columnas nulables `contrato_id` y `control_id`— permitiría el estado imposible «ninguna de las dos», que ninguna invariante podría descartar. `Origen` desambigua siempre y es obligatorio.

**«¿Por qué el catálogo no guarda historial de precios?»** Porque RN-26 ya está garantizada por la copia: el contrato no depende del catálogo para conocer su precio. Un historial sería auditoría, no invariante, y este es un subdominio genérico donde no se añade estructura que ninguna regla exija. Queda anotado en §20 como extensión natural.

**«¿Por qué `COMPLETADO` se deriva en vez de almacenarse siempre?»** Un contrato está completado cuando `hoy > Vigencia.FechaFin`; eso es aritmética, no un hecho que alguien decida. Las consultas usan `EstadoDerivado(hoy)` y nunca la columna. Pero la columna **sí se materializa**: el proceso programado `TareasProgramadas` cierra con `Completar(hoy)` todos los contratos vencidos una vez por día de La Paz y publica `contrato.completado`, y el handler de contratación repite el cierre del mismo paciente y tipo como red de seguridad. Ese cierre (C12) es lo que hace viable el respaldo físico de RN-19 (§14.3): un índice único filtrado por `estado = 'ACTIVO'` solo es correcto si `ACTIVO` significa de verdad «vigente hoy» en el instante en que importa, que es justo el de recontratar. `CANCELADO`, en cambio, no se deriva nunca: es una decisión, no el paso del tiempo.

**«¿Por qué el precio del catering es uno solo, si el plan puede durar 15 o 30 días?»** Porque la duración no es una elección comercial (RN-01b): se hereda del plan. Un artículo de catálogo por duración implicaría que alguien elige la duración al contratar, que es exactamente lo que RN-01b prohíbe. Si el negocio quisiera precios diferenciados, el cambio sería añadir un segundo `ServicioCatalogo` de tipo `CATERING` y elegir por duración; el modelo lo admite, la regla de hoy no lo pide.

**«¿Por qué `PacienteConocido` no es un agregado?»** Porque no tiene ninguna invariante de dominio propia: su corrección depende enteramente de la idempotencia de los dos eventos que lo alimentan (§9.4). No pasa por `IRepository<T>`, se accede por `IPacienteConocidoStore` y persiste con su propio `SaveChangesAsync`, fuera del `UnitOfWork`, porque no emite eventos de dominio y el recorrido del `ChangeTracker` no le aporta nada.

---

## 6. Invariantes

Prefijo `C`, numeración estable y no reutilizable: los códigos no se renumeran ni se reutilizan. Para cada una: enunciado, dónde se hace cumplir, qué `RN` implementa, código de error y su `ErrorType` con el HTTP resultante.

| # | Invariante | Dónde se hace cumplir | RN | Error · `ErrorType` · HTTP |
|---|---|---|---|---|
| **C1** | Solo se contrata para un **paciente conocido**: debe existir su `PacienteConocido`, alimentado por `PacienteRegistrado`. | Handler `ContratarServicioCommandHandler` — Application | RN-05 | `C1_PACIENTE_DESCONOCIDO` · `Validation` · 400 |
| **C2** | Contratar `CATERING` exige que el paciente tenga **plan alimenticio activo** replicado. | Handler `ContratarServicioCommandHandler` — Application | RN-03, RN-01b | `C2_SIN_PLAN_ACTIVO` · `Validation` · 400 |
| **C3** | Máximo **un contrato `CATERING` `ACTIVO` o `PENDIENTE_CONFIRMACION` por paciente**, comprobando además que la vigencia **solape**. **No aplica a `EVALUACION` ni a `ASESORAMIENTO`**: RN-19 exige la unicidad solo para catering, y un paciente puede contratar varias evaluaciones (§6.1). | Handler `ContratarServicioCommandHandler` — Application **y** índice único filtrado en base de datos | RN-19 | `C3_CATERING_YA_ACTIVO` · `Conflict` · 409 |
| **C4** | Un contrato de catering dura **15 o 30 días** (`DuracionDias ∈ {15, 30}`). La vigencia se deriva del plan activo: `fechaInicio` y `duracionDias` se copian de la réplica y el cliente no envía fechas (RN-01b, en el handler). | **Agregado `Contrato` — Domain**, en `ContratarCatering` | RN-01b, RN-01 | `C4_DURACION_INVALIDA` · `Validation` · 400 |
| **C5** | **Todo contrato `ACTIVO` tiene su factura, emitida en el mismo commit que lo activa**, con el precio que quedó copiado del catálogo al contratar. `EVALUACION` y `ASESORAMIENTO` se facturan al contratar; el catering, **al confirmarse** el calendario. Un catering `PENDIENTE_CONFIRMACION` o `ANULADO` no tiene factura. | Handlers `ContratarServicioCommandHandler` y `ConfirmarContratoCateringCommandHandler` + `UnitOfWork` — Application | RN-05 | — (garantía estructural: falla el commit completo) |
| **C6** | La factura pasa a `PAGADA` **solo desde** `EMITIDA`, y a `ANULADA` **solo desde** `EMITIDA`. Ambos son terminales. | Agregado `Factura` — **Domain** | RN-18 | `C6_ESTADO_FACTURA_INVALIDO` · `Conflict` · 409 |
| **C7** | Se genera `ControlAdicional` cobrable **solo si** el tipo de evaluación es `CONTROL` **y** el paciente **no** tiene catering vigente en la fecha de la evaluación. | Handler `ProcesarEvaluacionRegistradaCommandHandler` — Application | RN-06 | — (no generar no es error: responde 200) |
| **C8** | Cancelar un contrato anula su factura **solo si está `EMITIDA`**. Una factura `PAGADA` permanece `PAGADA`. | Handler `CancelarContratoCommandHandler` — Application | RN-18 | — (rama condicional, no error) |
| **C9** | No se contrata un servicio **inactivo** en el catálogo. | Handler `ContratarServicioCommandHandler` — Application | RN-01 | `C9_SERVICIO_INACTIVO` · `Validation` · 400 |
| **C10** | Máximo **un `ControlAdicional` por `evaluacionId`**: reprocesar `EvaluacionRegistrada` no duplica el cobro. | Handler `ProcesarEvaluacionRegistradaCommandHandler` — Application **y** índice único sobre `evaluacion_id` | Catálogo (`evaluacion.registrada`) | — (segunda vez: 200 sin efecto) |
| **C11** | El total **siempre se calcula**: `Subtotal = Σ líneas`, `Impuesto = Subtotal × pct / 100`, `Total = Subtotal + Impuesto`. La factura exige al menos una línea y `0 ≤ pct ≤ 100`. **Ninguno de los tres importes se recibe desde fuera.** | Agregado `Factura` — **Domain** | RN-25 | `C11_FACTURA_SIN_LINEAS`, `C11_PORCENTAJE_IMPUESTO_INVALIDO` · `Validation` · 400 |
| **C12** | Un contrato solo se **completa** si estaba `ACTIVO` y su vigencia ya terminó. El escritor normal es el **proceso diario**; la recontratación lo repite como red de seguridad. | Agregado `Contrato` — **Domain**, invocado por `CompletarContratosVencidosCommandHandler` (job `TareasProgramadas`) y por `ContratarServicioCommandHandler` | RN-20 | `C12_CONTRATO_NO_COMPLETABLE` · `Conflict` · 409 |
| **C13** | El pago es **único y exacto**: un contrato registra a lo sumo un `Pago`, y su monto y moneda coinciden con el total de la factura. No hay pagos parciales ni cuotas. | Monto y moneda: handler `RegistrarPagoCommandHandler` — Application. Unicidad: agregado `Contrato` — **Domain** | RN-18 | `C13_PAGO_NO_COINCIDE_CON_TOTAL` · `Validation` · 400 · `C13_PAGO_YA_REGISTRADO` · `Conflict` · 409 |
| **C14** | Un contrato `CANCELADO` es **terminal**: no admite pago ni una segunda cancelación. Solo se paga o se cancela un contrato `ACTIVO`: un catering pendiente no tiene factura y se anula por la saga (C23). | Agregado `Contrato` — **Domain** | RN-20 | `C14_CONTRATO_ESTADO_INVALIDO`, `C14_CONTRATO_NO_CANCELABLE` · `Conflict` · 409 |
| **C15** | El contrato **copia** el precio vigente del catálogo al contratar; un cambio posterior no lo altera. El servicio del catálogo exige nombre y solo admite cambio de precio si está activo. Hay **un solo servicio activo por tipo** (respaldo físico: `ux_servicios_catalogo_tipo_activo`). | Agregado `ServicioCatalogo` — **Domain**, vía `ObtenerServicioParaContrato()` con `Money.Clonar()`; la unicidad por tipo en `CrearServicioCatalogoCommandHandler` + índice | RN-26 | `C15_SERVICIO_NOMBRE_REQUERIDO` · `Validation` · 400 · `C15_SERVICIO_CATALOGO_INACTIVO`, `C15_SERVICIO_TIPO_YA_ACTIVO` · `Conflict` · 409 |
| **C16** | Al publicar `ServicioContratado`, `pacienteNombre` y `nroIdentificacion` salen **de la réplica local**, nunca de una consulta a BC1. Si la réplica falta, es un fallo interno, no del cliente. | Política `PublicarServicioContratadoHandler` — Application | RN-12, §9.4 | `PACIENTE_SIN_REPLICA` · `Failure` · 400 |
| **C17** | `Vigencia` es coherente: `DuracionDias > 0`, `FechaFin ≥ FechaInicio` y **`FechaFin = FechaInicio + DuracionDias − 1`**. | VO `Vigencia` — **Domain** | RN-01 | `C17_VIGENCIA_FECHAS_INVALIDAS`, `C17_VIGENCIA_DURACION_INCOHERENTE` · `Validation` · 400 |
| **C18** | `Money` nunca es negativo, su **moneda pertenece a la lista cerrada `{ BOB, USD }`**, y solo se suma entre la misma moneda. | VO `Money` — **Domain** | RN-25 | `C18_MONEY_MONTO_NEGATIVO`, `C18_MONEY_MONEDA_INVALIDA`, `C18_MONEY_MONEDAS_INCOMPATIBLES` · `Validation` · 400 |
| **C19** | `LineaFactura` exige concepto y `Cantidad > 0`; su `Subtotal` **se calcula** y no se recibe ni se persiste. | Entidad `LineaFactura` — **Domain** | RN-25 | `C19_LINEA_CONCEPTO_REQUERIDO`, `C19_LINEA_CANTIDAD_INVALIDA` · `Validation` · 400 |
| **C20** | `Pago` exige `Monto > 0`; una referencia nula se normaliza a cadena vacía, nunca a `null`. | VO `Pago` — **Domain** | RN-18 | `C20_PAGO_MONTO_INVALIDO` · `Validation` · 400 |
| **C21** | `ControlAdicional` nace con `Cobro > 0` y sin pagar, y **se paga una sola vez**. | Agregado `ControlAdicional` — **Domain** | RN-06, RN-18 | `C21_CONTROL_COBRO_INVALIDO` · `Validation` · 400 · `C21_CONTROL_YA_PAGADO` · `Conflict` · 409 |
| **C22** | Ningún identificador tipado admite `Guid.Empty`. | VOs de ID — **Domain** | — | `ID_INVALIDO` · `Validation` · 400 |
| **C23** | **Saga de contratación de catering**: el catering nace `PENDIENTE_CONFIRMACION` y solo por `ContratarCatering`; se **confirma** (→ `ACTIVO`) o se **anula** (→ `ANULADO`) una sola vez y solo desde `PENDIENTE_CONFIRMACION`. | Agregado `Contrato` — **Domain** | RN-05, RN-19 | `C23_CATERING_REQUIERE_CONFIRMACION`, `C23_SERVICIO_NO_ES_CATERING` · `Validation` · 400 · `C23_CONTRATO_NO_CONFIRMABLE`, `C23_CONTRATO_NO_ANULABLE` · `Conflict` · 409 |

### 6.1 Invariantes de orquestación: las que el agregado no garantiza

**C1, C2, C3, C5, C7, C8, C9, C10, C16 y la mitad de C13** son invariantes de orquestación: cruzan agregados, consultan el repositorio o dependen del read model. Ningún agregado puede garantizarlas por sí mismo, porque ninguno ve más allá de sus propios límites.

| Invariante | Por qué el agregado no puede | Qué necesita |
|---|---|---|
| C1 | `Contrato` no conoce la réplica de pacientes | Lectura de `IPacienteConocidoStore` |
| C2 (y la derivación de la vigencia, RN-01b) | La vigencia del catering vive en la réplica del plan, no en el contrato | Lectura de `IPacienteConocidoStore`. La regla 15/30 (C4) la comprueba el agregado |
| C3 | Es una regla sobre **el conjunto** de contratos de un paciente | `IContratoRepository.ExisteCateringActivoParaPacienteAsync` |
| C5 | Es una regla sobre dos agregados a la vez (`Contrato` y `Factura`) | Un solo `UnitOfWork.CommitAsync`, al contratar o al confirmar el catering |
| C7 | Cruza `ControlAdicional`, `Contrato` y `ServicioCatalogo` | Tres repositorios |
| C8 | Cruza `Contrato` y `Factura` | Dos repositorios |
| C9 | El estado del catálogo no está en el contrato | `IServicioCatalogoRepository.GetByTipoAsync` |
| C10 | Es una regla sobre el conjunto de controles | `IControlAdicionalRepository.ExistePorEvaluacionAsync` |
| C13 (monto exacto) | El total está en `Factura`, el pago en `Contrato` | Dos repositorios |
| C16 | El agregado no tiene acceso a réplicas de otros contextos | `IPacienteConocidoStore` |

**Su error se cataloga igualmente en el vocabulario `C` del dominio.** Es válido que un `*Errors` declare errores que solo se lanzan desde handlers de Application: que un error esté catalogado en el dominio **no** significa que el agregado lo garantice. La razón para catalogarlos con el mismo prefijo es la trazabilidad: `C3_CATERING_YA_ACTIVO` se lee en un log y se encuentra en un segundo en esta tabla, en la de §13 y en la de §16, sin que haga falta saber en qué capa vive. Lo que este documento sí hace es decir, para cada invariante, **dónde** se hace cumplir realmente: la columna «Dónde se hace cumplir» de §6 es normativa.

Las clases que los declaran viven en `Contratos.Application/Errors/`: `ContratosErrors` (C1, C2, C3, C13 parcial, `CONTRATO_NO_ENCONTRADO`, `PACIENTE_SIN_REPLICA`), `CatalogoErrors` (C9, `C15_SERVICIO_TIPO_YA_ACTIVO`, `SERVICIO_NO_ENCONTRADO`, `CATALOGO_MAL_CONFIGURADO`), `ControlesErrors` y `FacturasErrors` (búsquedas). Las de `Contratos.Domain` son `ContratoErrors` (C4, C12, C13 parcial, C14, C23), `FacturaErrors`, `ServicioCatalogoErrors` (que usan también el VO `Servicio`), `ControlAdicionalErrors`, `MoneyErrors`, `VigenciaErrors`, `PagoErrors` y `LineaFacturaErrors`; `ID_INVALIDO` lo construye `TypedIdValidator`.

### 6.2 Las cuatro invariantes que hay que entender bien

**C5 — facturación al momento de contratar (RN-05).** Es la frase literal del caso de estudio. Para `EVALUACION` y `ASESORAMIENTO` la factura se construye **antes** que el contrato —porque el contrato necesita su `FacturaId`— y ambos se confirman en un único `SaveChanges`. Para el **catering** la contratación termina cuando BC4 confirma que puede entregar (saga, §21.4): la factura se emite en el mismo commit que pasa el contrato a `ACTIVO`, que sigue siendo «al momento de la contratación». Así nunca hay que compensar una factura ya emitida si el calendario se rechaza. En los dos casos, si algo falla no queda ni contrato activo ni factura.

**C7 — el control se cobra aparte solo sin catering (RN-06).** Sostiene HU-22 y HU-24, y tiene **dos condiciones que se confunden con facilidad**:

- El **tipo** de evaluación decide si *puede* haber cobro: solo `CONTROL`. Una `INICIAL` pertenece a la consulta inicial, que ya se facturó como `EVALUACION` al contratar (paso 2 del flujo del caso de estudio). Una `QUINCENAL` es por definición una evaluación incluida en un catering vigente —BC1 lo garantiza con su invariante `P7_QUINCENAL_REQUIERE_CATERING`—, así que no se cobra nunca; y si llegara una `QUINCENAL` sin catering, BC3 tampoco la cobra: sería un dato inconsistente del upstream, no una venta.
- La **vigencia del catering en la fecha de la evaluación** decide si el cobro *existe*: con catering vigente no se genera nada.

**RN-06 es una lectura binaria, no un contador.** El error de modelado más tentador es implementar «15 días → 1 evaluación incluida, 30 días → 2» como un contador de evaluaciones consumidas y cobrar la tercera. **RN-06 es una lectura binaria:** mientras haya catering vigente en la fecha, **nunca** se cobra, sin importar cuántas evaluaciones lleve el paciente. La frase del enunciado es «los controles se cobran a parte **si es que no se contrató** servicio de catering»: la condición es la contratación, no un cupo. La duración del plan **acota** cuántas quincenales caben —quince días dan margen para una, treinta para dos—, pero eso es aritmética de la vigencia, no una cuota que haya que llevar.

El resultado de «no cobrar» es un **efecto nulo, no un error**: BC3 no puede rechazar un hecho ya ocurrido en BC1 por una decisión comercial propia, y un rechazo mandaría el mensaje a la DLQ sin que haya nada que revisar.

**C4 — RN-01b, la duración no se elige.** `ContratarServicioCommand` **no tiene campos de fecha para catering**. El handler lee `PlanFechaInicio` y `PlanDuracionDias` de `PacienteConocido` y construye `Vigencia.Desde(fechaInicio, duracionDias)`; si la réplica no tiene esas fechas, es `C2_SIN_PLAN_ACTIVO` (D2: nunca un 500). La regla 15/30 la comprueba **el agregado** en `Contrato.ContratarCatering`: si la duración no es 15 ni 30, falla con `C4_DURACION_INVALIDA` en vez de crear una vigencia arbitraria: un catering de 22 días sería catering sin recetas para siete de ellos. Es la invariante que mantiene alineados BC2, BC3 y BC4. El cálculo exacto está en §9.2.

**C3 — RN-19, un catering activo por paciente.** Se valida en el handler, que da el mensaje correcto, **y** se respalda con un índice único filtrado en base de datos, que cubre la carrera entre dos contrataciones concurrentes (§14.3, defensa en profundidad). El índice cubre `ACTIVO` y `PENDIENTE_CONFIRMACION` y es viable porque C12 —el proceso diario y, como red de seguridad, el cierre al recontratar— garantiza que ningún contrato vencido conserve `estado = 'ACTIVO'` en el instante en que se intenta recontratar. Para catering el handler comprueba además el **solape de vigencias**, porque la pregunta comercial real es «¿tiene catering el día en que empezaría el nuevo?», más estricta que la del índice.

---

## 7. Máquinas de estado

### 7.1 `Contrato` — `EstadoContrato`

```mermaid
stateDiagram-v2
    direction LR
    [*] --> ACTIVO : Contrato.Contratar (EVALUACION, ASESORAMIENTO)
    [*] --> PENDIENTE_CONFIRMACION : Contrato.ContratarCatering

    PENDIENTE_CONFIRMACION --> ACTIVO : Contrato.Confirmar (calendario.creado)
    PENDIENTE_CONFIRMACION --> ANULADO : Contrato.Anular (calendario.rechazado o TIMEOUT)

    ACTIVO --> CANCELADO : Contrato.Cancelar
    ACTIVO --> COMPLETADO : Contrato.Completar con hoy mayor que Vigencia.FechaFin
    ACTIVO --> ACTIVO : Contrato.RegistrarPago

    CANCELADO --> [*]
    COMPLETADO --> [*]
    ANULADO --> [*]

    note left of PENDIENTE_CONFIRMACION
        Saga de catering. Sin factura:
        no admite pago ni
        cancelación. Ocupa el
        lugar de C3.
    end note

    note right of ACTIVO
        Único estado que admite
        pago, cancelación y cierre.
        EstadoDerivado devuelve
        COMPLETADO en cuanto la
        vigencia pasa, aunque la
        columna siga diciendo ACTIVO.
    end note

    note left of CANCELADO
        Terminal. C14 rechaza
        un segundo Cancelar y
        cualquier RegistrarPago.
    end note

    note right of COMPLETADO
        Terminal. RN-20: no hay
        renovación automática;
        el paciente recontrata.
    end note
```

| Transición | Método | Guarda | Error si no se cumple |
|---|---|---|---|
| `[*] → ACTIVO` | `Contratar` | No es `CATERING` (C23), vigencia coherente (C17), factura ya emitida (C5) | `C23_CATERING_REQUIERE_CONFIRMACION`, 400; o falla el commit completo |
| `[*] → PENDIENTE_CONFIRMACION` | `ContratarCatering` | Es `CATERING` (C23), 15 o 30 días (C4), vigencia coherente (C17) | `C23_SERVICIO_NO_ES_CATERING` / `C4_DURACION_INVALIDA`, 400 |
| `PENDIENTE_CONFIRMACION → ACTIVO` | `Confirmar(facturaId)` | `Estado == PENDIENTE_CONFIRMACION` (C23); la factura se emite en el mismo commit (C5) | `C23_CONTRATO_NO_CONFIRMABLE`, 409 |
| `PENDIENTE_CONFIRMACION → ANULADO` | `Anular(motivo, descripcion)` | `Estado == PENDIENTE_CONFIRMACION` (C23) | `C23_CONTRATO_NO_ANULABLE`, 409 |
| `ACTIVO → CANCELADO` | `Cancelar` | `Estado == ACTIVO` (C14) | `C14_CONTRATO_NO_CANCELABLE`, 409 |
| `ACTIVO → COMPLETADO` | `Completar(hoy)` | `Estado == ACTIVO` y `hoy > Vigencia.FechaFin` (C12) | `C12_CONTRATO_NO_COMPLETABLE`, 409 |
| `ACTIVO → ACTIVO` | `RegistrarPago` | `Estado == ACTIVO` y `Pago is null` (C13, C14) | `C14_CONTRATO_ESTADO_INVALIDO` / `C13_PAGO_YA_REGISTRADO`, 409 |

**`COMPLETADO` se lee derivado y lo escribe el proceso diario.** `EstadoDerivado(hoy)` devuelve el estado guardado si no es `ACTIVO`; para un `ACTIVO`, `COMPLETADO` si `hoy > Vigencia.FechaFin` y `ACTIVO` en otro caso: es lo que usan todas las consultas. La columna la actualiza el job `TareasProgramadas` una vez por día de La Paz, que completa los vencidos y publica `contrato.completado`; el handler de contratación repite el cierre del mismo paciente y tipo como red de seguridad, por si el job todavía no corrió. «Hoy» es siempre el de `America/La_Paz` con un reloj inyectable (D7). Ver §5.7 y la decisión correspondiente en §18.

**La saga y el job pueden tocar el mismo contrato a la vez** (un `calendario.creado` tardío contra el TIMEOUT). La tabla `contratos` usa `xmin` como token de concurrencia: el segundo commit falla con `DbUpdateConcurrencyException`, el consumidor lo reintenta una vez (M3) y ya encuentra el contrato fuera de `PENDIENTE_CONFIRMACION`, así que no tiene efecto.

### 7.2 `Factura` — `EstadoFactura`

```mermaid
stateDiagram-v2
    direction LR
    [*] --> EMITIDA : Factura.Emitir

    EMITIDA --> PAGADA : Factura.MarcarPagada
    EMITIDA --> ANULADA : Factura.Anular

    PAGADA --> [*]
    ANULADA --> [*]

    note right of EMITIDA
        Único estado no terminal.
        Nace con Subtotal, Impuesto
        y Total ya calculados, C11.
    end note

    note left of PAGADA
        Terminal. Una factura pagada
        NUNCA se anula: revertir un
        cobro exige nota de crédito,
        fuera de alcance.
    end note

    note right of ANULADA
        Terminal. Se alcanza al
        cancelar un contrato cuya
        factura seguía EMITIDA, C8.
    end note
```

| Transición | Método | Guarda | Error si no se cumple |
|---|---|---|---|
| `[*] → EMITIDA` | `Emitir` | Al menos una línea, `0 ≤ pct ≤ 100` (C11) | `C11_FACTURA_SIN_LINEAS` / `C11_PORCENTAJE_IMPUESTO_INVALIDO`, 400 |
| `EMITIDA → PAGADA` | `MarcarPagada` | `Estado == EMITIDA` (C6) | `C6_ESTADO_FACTURA_INVALIDO`, 409 |
| `EMITIDA → ANULADA` | `Anular` | `Estado == EMITIDA` (C6) | `C6_ESTADO_FACTURA_INVALIDO`, 409 |

**`PAGADA` y `ANULADA` son terminales, y eso es exactamente lo que sostiene C8.** Al cancelar un contrato cuya factura ya está `PAGADA`, la factura no se toca: anular un documento ya cobrado crearía un descuadre contable silencioso. El resultado por estado está en §12.3.

### 7.3 `ControlAdicional`

```mermaid
stateDiagram-v2
    direction LR
    [*] --> NoPagado : ControlAdicional.Generar
    NoPagado --> Pagado : ControlAdicional.MarcarPagado
    Pagado --> [*]

    note right of NoPagado
        Pagado = false.
        Nace con Cobro mayor que cero
        y con su Factura ya emitida
        en el mismo commit.
    end note

    note left of Pagado
        Pagado = true. Terminal.
        C21 rechaza un segundo
        MarcarPagado con 409.
    end note
```

`ControlAdicional` no tiene un enum de estado propio: su ciclo es un booleano `Pagado` con una sola transición irreversible. Modelar un enum de dos valores no aportaría nada que el booleano no exprese, y el estado del documento —el que realmente importa para contabilidad— vive en `Factura.Estado`, que es su única fuente de verdad.

### 7.4 Entidades sin ciclo de vida

| Elemento | Por qué no tiene estados |
|---|---|
| `ServicioCatalogo` | Tiene un `bool Activo` con dos transiciones triviales e idempotentes; `Desactivar()` llamado dos veces no falla. No hay secuencia que proteger, así que no hay máquina de estados. |
| `LineaFactura` | **Inmutable por construcción.** Se crea con la factura y nunca cambia: modificar una línea después de emitir el documento descuadraría el total que C11 ya garantizó. |
| `Money`, `Servicio`, `Vigencia`, `Pago` | Son Value Objects: no tienen identidad y por definición no tienen ciclo de vida. Un cambio produce una instancia nueva, nunca una mutación. |
| `PacienteConocido` | Es un read model, no un agregado. Sus campos se sobrescriben por upsert idempotente; no hay transiciones legales que definir porque no hay reglas que violar. |

---

## 8. Eventos de dominio y políticas

### 8.1 Eventos de dominio

Los emiten los agregados con `AddDomainEvent` y los publica MediatR desde `UnitOfWork.CommitAsync`, **antes** de `SaveChangesAsync` (§14.4).

| Evento de dominio | Quién lo emite | Cuándo | Payload | Quién reacciona |
|---|---|---|---|---|
| `ServicioContratado` | `Contrato.Contratar`, `Contrato.ContratarCatering` | Al crear el contrato | `ContratoId`, `PacienteId`, `TipoServicio`, `DuracionDias` (`int`, no nulable), `FechaInicio` | `PublicarServicioContratadoHandler` |
| `FacturaEmitida` | `Factura.Emitir` | Al emitir la factura | `FacturaId`, `PacienteId`, `Origen`, `ReferenciaId`, `Total` (`Money`), `Fecha` | `PublicarFacturaEmitidaHandler` |
| `PagoRegistrado` | `Contrato.RegistrarPago` | Al registrar el cobro | `ContratoId`, `Pago` | — (interno) |
| `ContratoCancelado` | `Contrato.Cancelar` | Al cancelar | `ContratoId`, `FacturaId` | `PublicarContratoCanceladoHandler` |
| `ContratoCompletado` | `Contrato.Completar` | Al cerrar por vencimiento | `ContratoId`, `PacienteId`, `TipoServicio`, `FechaFin` | `PublicarContratoCompletadoHandler` |
| `ContratoConfirmado` | `Contrato.Confirmar` | Al confirmarse el calendario | `ContratoId`, `PacienteId`, `TipoServicio`, `FacturaId` | `PublicarContratoConfirmadoHandler` |
| `ContratoAnulado` | `Contrato.Anular` | Al compensar la saga | `ContratoId`, `PacienteId`, `TipoServicio`, `Motivo`, `Descripcion` | `PublicarContratoAnuladoHandler` |
| `ControlAdicionalGenerado` | `ControlAdicional.Generar` | Al generar el control | `ControlId`, `PacienteId`, `EvaluacionId`, `Cobro` | — (interno) |
| `PrecioActualizado` | `ServicioCatalogo.ActualizarPrecio` | Al cambiar un precio | `ServicioId`, `PrecioAnterior`, `PrecioNuevo` | — (interno) |

`PagoRegistrado`, `ControlAdicionalGenerado` y `PrecioActualizado` son **estrictamente internos**: no cruzan ninguna frontera de contexto y no tienen handler. Los demás se traducen a eventos de integración (§21.2). Existen como punto de enganche auditable y como registro explícito de qué hechos del dominio son significativos. `PrecioActualizado`, en particular, es el hecho que RN-26 vuelve inofensivo: lleva precio anterior y nuevo, y ningún contrato lo escucha.

### 8.2 Políticas

| Política | Escucha | Qué hace |
|---|---|---|
| `PublicarServicioContratadoHandler` | `ServicioContratado` | Compone `servicio.contratado` combinando el evento de dominio con la réplica `PacienteConocido` (C16), convierte los enums a string y anula `duracionDias` para todo tipo que no sea `CATERING`. Entrega el resultado a `IIntegrationEventPublisher`. |
| `PublicarFacturaEmitidaHandler` | `FacturaEmitida` | Aplana `Total` (`Money`) en `monto` + `moneda`, convierte `Origen` a string y publica `factura.emitida`. |
| `PublicarContratoCanceladoHandler`, `PublicarContratoCompletadoHandler` | `ContratoCancelado`, `ContratoCompletado` | Publican `contrato.cancelado` y `contrato.completado` (§21.2). La fecha de cancelación es el «hoy» de La Paz (D7). |
| `PublicarContratoConfirmadoHandler`, `PublicarContratoAnuladoHandler` | `ContratoConfirmado`, `ContratoAnulado` | Publican `contrato.confirmado` y `contrato.anulado` (saga, §21.2) con la fecha del reloj inyectado en UTC-4. |

**Ninguna muta estado.** Son traductoras puras: componen el evento de integración y lo entregan a `IIntegrationEventPublisher`, que escribe una fila en `outbox_messages` con el mismo `DbContext`. Como `UnitOfWork.CommitAsync` las despacha **antes** de `SaveChangesAsync` (§14.4), la fila del outbox y los agregados se guardan en **una sola transacción** (M4): si `SaveChangesAsync` falla, tampoco queda evento. Una política que necesitara datos ya persistidos —por ejemplo, releer la factura recién guardada— no funcionaría con este orden; la solución no sería reordenar el commit sino mover el efecto a un handler posterior.

### 8.3 Evento de dominio ≠ evento de integración

Lo que emite el agregado no es el objeto que cruza la frontera. El dominio no tiene acceso a réplicas de otros contextos ni conoce las reglas de nulidad del contrato externo, así que solo emite lo que puede calcular por sí mismo; `Application` compone el resto.

| Diferencia | Evento de dominio | Evento de integración | Por qué |
|---|---|---|---|
| `pacienteNombre`, `nroIdentificacion` | Ausentes | Presentes | Viven en la réplica, no en el agregado `Contrato` (C16). |
| `duracionDias` | `int`, siempre presente | `int?`, nulo salvo `CATERING` | Todo contrato tiene una `Vigencia` con duración —una evaluación dura un día—; la nulidad es una regla del **contrato externo**, no del dominio. |
| `Total` | `Money` | `monto` + `moneda` separados | El catálogo fija dos campos planos. |
| Enums | Tipos .NET | String en mayúsculas | Serialización de eventos (§9.3). |
| `Fecha` | `DateOnly` | `date` serializado `YYYY-MM-DD` | Serialización de eventos (§9.3). |

---

## 9. Integración con otros contextos

Los contratos campo a campo de todos los eventos son los del catálogo de eventos del sistema (§5 y §5.1): **no se duplican aquí**. Esta sección dice qué hace BC3 con cada evento (traductor, manejador, idempotencia) y qué reglas técnicas de serialización aplica. La topología del broker y la tabla completa de routing keys están en §21.

### 9.1 Eventos publicados

Los emiten políticas de `Application/EventHandlers/` que reaccionan a un evento de dominio (§8.2) y entregan el resultado a `IIntegrationEventPublisher`, cuya implementación escribe en el outbox dentro de la misma transacción (M4, §21.1).

| Routing key | Política | Cuándo se publica | Detalle propio de BC3 |
|---|---|---|---|
| `servicio.contratado` | `PublicarServicioContratadoHandler` | Al crear el contrato (`Contrato.Contratar` / `ContratarCatering`), en el commit que lo crea. Se publica **una sola vez** por contrato | `pacienteNombre` y `nroIdentificacion` salen de la réplica `PacienteConocido` (C16). `duracionDias` es `null` salvo `CATERING` (la nulidad la impone la política, no el dominio). `fechaInicio` **nunca** es nula: para `CATERING` es la del plan; para los otros dos, la fecha de contratación. El evento es uno solo para los tres tipos y BC4 no puede crear el calendario sin `fechaInicio` |
| `factura.emitida` | `PublicarFacturaEmitidaHandler` | En el mismo commit que emite la factura: al contratar `EVALUACION`/`ASESORAMIENTO`, al confirmarse un catering y al generar un control adicional | `monto` es el **Total** con impuesto incluido, nunca el subtotal; `monto` y `moneda` viajan separados. `referenciaId` es el `ContratoId` si el origen es `CONTRATACION` y el `ControlId` si es `CONTROL_ADICIONAL`. Es informativo (M8) |
| `contrato.cancelado` | `PublicarContratoCanceladoHandler` | Al cancelar | La fecha de cancelación es el «hoy» de La Paz (D7) |
| `contrato.completado` | `PublicarContratoCompletadoHandler` | Al cerrar por vencimiento (proceso diario) | Lleva `fechaFin` |
| `contrato.confirmado` | `PublicarContratoConfirmadoHandler` | Al confirmarse el calendario del catering | Informativo (M8). La fecha viene del reloj inyectado en UTC-4 |
| `contrato.anulado` | `PublicarContratoAnuladoHandler` | Al compensar la saga | `motivoCodigo` es `CALENDARIO_RECHAZADO` o `TIMEOUT` |

**`moneda` es `string`, no el enum `Moneda` de §5.5, a propósito.** El catálogo tipa `moneda` de `factura.emitida` como `string`; esta implementación sigue el contrato que realmente viaja por el bus. No se cambia a enum sin que el catálogo lo pida primero.

### 9.2 Eventos consumidos

Cada routing key tiene un manejador en `Application/Integracion/Manejadores/` (`IManejadorEventoIntegracion`) que deserializa el payload con `JsonEntrante` y envía un command por MediatR. Un payload que no se puede leer o que no trae un identificador obligatorio lanza `JsonException` y va directo a la DLQ (M3, §21.3). Todos los manejadores comprueban sus ids con `JsonEntrante.Requerido`: `pacienteId` en `paciente.registrado`, `paciente_id` y `plan_id` en `plan_nutricional.creado`, `pacienteId` y `evaluacionId` en `evaluacion.registrada`, y `contrato_id` en `calendario.*` (`ManejadoresIdObligatorioTests`).

#### `paciente.registrado` — BC1 → BC3

Manejador: `PacienteRegistradoManejador` → `ProcesarPacienteRegistradoCommand`.

| Campo | Tipo | Qué hace BC3 con él |
|---|---|---|
| `pacienteId` | guid | Clave primaria de la réplica |
| `nombre` | string | Se guarda; viaja después en `servicio.contratado` |
| `nroIdentificacion` | string | Se guarda; requerido por RN-12 para la etiqueta de BC5 |
| `contacto` | `Contacto` | **Se deserializa y se descarta** |

**Qué hace el handler:** convierte `pacienteId` a `PacienteId` (C22 rechaza `Guid.Empty`); busca la fila de `PacienteConocido` por clave primaria; si existe, sobrescribe `Nombre` y `NroIdentificacion`, y si no, inserta la fila con esos dos campos y los del plan en `null`; persiste con su propio `SaveChangesAsync`. **Rechaza** solo un `pacienteId` vacío. No rechaza un reprocesamiento —es su comportamiento normal— ni un nombre distinto: el último gana.

**`contacto` se acepta porque el contrato lo incluye, y se descarta porque BC3 no lo necesita.** Deserializarlo tipado hace que un cambio del contrato rompa la compilación en vez de fallar en ejecución.

#### `plan_nutricional.creado` — BC2 → BC3

Manejador: `PlanNutricionalCreadoManejador` (payload en snake_case) → `ProcesarPlanAsignadoCommand(pacienteId, planId, fechaInicio, duracionDias)`. Del evento solo se leen `plan_id`, `paciente_id`, `fecha_inicio` y `duracion_dias`; el resto se ignora.

| Campo | Qué hace BC3 con él |
|---|---|
| `plan_id` | Se guarda en la réplica: distingue «reprocesan el mismo plan» de «llegó un plan distinto» |
| `paciente_id` | Localiza la fila de la réplica |
| `fecha_inicio` | **Se guarda: es la fecha de inicio del futuro catering (RN-01b)** |
| `duracion_dias` | **Se guarda: es la duración del futuro catering (RN-01b)** |

**Qué hace el handler:** convierte `pacienteId` a `PacienteId`; busca la fila de la réplica y, si no existe, la crea con identidad vacía (ver «Orden de llegada» en §9.3); escribe `PlanId`, `TienePlanActivo = true`, `PlanFechaInicio` y `PlanDuracionDias`; persiste. **Rechaza** un `pacienteId` vacío. **No** valida que `duracionDias` sea 15 o 30: esa comprobación es C4 y pertenece al momento de contratar, porque rechazar el evento dejaría a BC3 sin réplica y convertiría un dato dudoso de BC2 en una caída de BC3.

**El cálculo exacto de la vigencia del catering (RN-01b).** Este es el punto donde BC3 traduce el plan en un contrato:

```
fechaInicio    := PacienteConocido.PlanFechaInicio
duracionDias   := PacienteConocido.PlanDuracionDias
si duracionDias ∉ {15, 30}  →  C4_DURACION_INVALIDA         // 400, no se contrata
vigencia       := Vigencia.Desde(fechaInicio, duracionDias)
                  ⇒ FechaInicio  = fechaInicio
                  ⇒ DuracionDias = duracionDias
                  ⇒ FechaFin     = fechaInicio + (duracionDias − 1) días
```

Ejemplo: un plan de **15 días** que empieza el **2026-09-07** produce una vigencia `2026-09-07 … 2026-09-21`, quince días contados con ambos bordes incluidos. Un plan de **30 días** desde la misma fecha produce `2026-09-07 … 2026-10-06`. **El `−1` es la definición de la regla:** sin él, un catering de 15 días abarcaría dieciséis fechas y el último día no tendría recetas asignadas en el plan de BC2. `EstaVigenteEn` devuelve verdadero en `FechaInicio` y en `FechaFin`, y falso el día siguiente.

`PlanAlimenticioAsignadoIntegrationEvent` (con `DiaDetalle`, `TiempoDetalle` y `RecetaDetalle`) es un record tipado del plan que se conserva con sus tests, pero ningún manejador lo consume (§19, DV-1).

#### `evaluacion.registrada` — BC1 → BC3

Manejador: `EvaluacionRegistradaManejador` → `ProcesarEvaluacionRegistradaCommand`.

| Campo | Tipo | Qué hace BC3 con él |
|---|---|---|
| `pacienteId` | guid | Localiza los contratos del paciente para preguntar por la vigencia del catering |
| `evaluacionId` | guid | **Clave de idempotencia (C10)** y campo persistido en `ControlAdicional` |
| `fecha` | date | Fecha contra la que se evalúa la vigencia del catering, y fecha del control |
| `tipo` | `string` | Primera condición de C7: solo `CONTROL` puede generar cobro. Llega como `string`, no como el enum `TipoEvaluacion` de BC1 (§5.5) |

**Qué hace el handler, paso a paso:**

1. Convierte `evaluacionId` a `EvaluacionId`.
2. **C10:** ¿existe ya un `ControlAdicional` con esa `EvaluacionId`? Si sí, retorna sin efecto. Va **primero**, antes que cualquier otra comprobación: el segundo intento no debe ni consultar la vigencia del catering ni tocar el catálogo.
3. **C7, primera condición:** si `tipo` no es `CONTROL` —comparación sin distinguir mayúsculas—, retorna sin efecto.
4. Convierte `pacienteId` a `PacienteId`.
5. **C7, segunda condición:** `TieneCateringVigenteEnAsync(pacienteId, fecha)`. Si es verdadero, retorna sin efecto (RN-06: la evaluación está incluida).
6. Resuelve del catálogo el servicio `EVALUACION` y toma su `PrecioVigente` clonado como cobro. Si el catálogo no lo tiene, `CATALOGO_MAL_CONFIGURADO` (`Failure`).
7. Genera `ControlId`, emite la `Factura` con `Origen = CONTROL_ADICIONAL` y `ReferenciaId = ControlId`, y crea el `ControlAdicional`.
8. Un solo `CommitAsync`: se publica `factura.emitida` (outbox) y se persiste todo.

**Qué rechaza:** un `evaluacionId` o un `pacienteId` vacíos (C22), y el catálogo sin servicio `EVALUACION`. **No rechaza nada más**: ni el reprocesamiento, ni un tipo distinto de `CONTROL`, ni la existencia de catering. Los tres son un efecto nulo y el mensaje se confirma.

**El monto del control es el precio vigente del servicio `EVALUACION` del catálogo.** Un control de seguimiento es, comercialmente, una evaluación suelta: cobrarla al precio del artículo de evaluación es coherente con RN-05 y evita inventar un cuarto artículo que el enunciado no menciona. A diferencia de la contratación, aquí **no** hay copia congelada del precio en un contrato: el control guarda su `Cobro` y su factura queda emitida, que es donde el importe se congela.

#### `calendario.creado` y `calendario.rechazado` — BC4 → BC3 (saga)

`CalendarioCreadoManejador` y `CalendarioRechazadoManejador` (payload en snake_case) envían `ConfirmarContratoCateringCommand` y `AnularContratoCateringCommand`. Solo leen `contrato_id` (y `motivo_codigo`/`motivo` en el rechazo). El detalle del flujo, el caso `contrato_id` nulo (§21.2) y el TIMEOUT están en §21.4.

### 9.3 Correlación, idempotencia y serialización

| Mensaje | Clave de idempotencia | Cómo se implementa la detección |
|---|---|---|
| `paciente.registrado` | `pacienteId` | **Sin detección explícita.** Operación absoluta: busca por clave primaria y sobrescribe los dos campos, o inserta. Reprocesar deja el mismo estado (*last-write-wins*). No puede duplicar porque `paciente_id` es la clave primaria de la réplica |
| `plan_nutricional.creado` | `pacienteId` + `planId` | **Sin detección explícita.** Operación absoluta sobre la misma fila: reprocesar el mismo `planId` no cambia nada; un `planId` distinto reemplaza la vigencia replicada, que es lo correcto (un solo plan activo por paciente, RN-19, lo garantiza BC2) |
| `evaluacion.registrada` | `evaluacionId` | **Detección explícita.** `IControlAdicionalRepository.ExistePorEvaluacionAsync(evaluacionId)` como primera instrucción del handler, **más** el índice único `ux_controles_evaluacion_id` como respaldo físico (C10) |
| `calendario.creado` / `calendario.rechazado` | `contrato_id` | El comando no tiene efecto si el contrato es desconocido o ya no está `PENDIENTE_CONFIRMACION` (§21.4) |

Todos los mensajes además pasan por el **inbox** (`eventos_procesados`, `message_id`, en la misma transacción que el efecto, M5, §21.3). La idempotencia propia de cada manejador (M6) es la segunda línea: un `message_id` nuevo con el mismo contenido tampoco duplica el efecto.

**Por qué la detección explícita solo hace falta en `evaluacion.registrada`.** Los dos primeros son operaciones absolutas y deterministas: reprocesarlas deja el mismo estado, así que la idempotencia sale gratis. El tercero **crea agregados nuevos con identidad propia**: sin detección, el mismo evento entregado dos veces por un bus *at-least-once* cobraría dos veces la misma evaluación al paciente.

**Orden de llegada.** `plan_nutricional.creado` puede llegar antes que `paciente.registrado`: los eventos vienen de dos contextos distintos y no hay orden garantizado. La réplica se crea igualmente, con identidad vacía, y el evento de identidad la completa después. Los dos son **conmutativos** porque escriben sobre grupos de campos disjuntos: uno toca `Nombre` y `NroIdentificacion`, el otro `PlanId`, `TienePlanActivo`, `PlanFechaInicio` y `PlanDuracionDias`. Contratar con la identidad todavía vacía no rompe nada, porque C1 exige la existencia de la fila y C16 detecta el caso degradado al publicar.

**Serialización de los eventos (M7).**

- Cada evento conserva el estilo de su productor: BC3 publica en **camelCase** con enums como string en mayúsculas y fechas `date` como `YYYY-MM-DD` (`Infrastructure/Messaging/JsonEventos.cs`: `JsonSerializerDefaults.Web` + `JsonStringEnumConverter`, nunca ordinales). Al consumir, `JsonEntrante.Leer` tolera los dos estilos (M7): pasa a camelCase las claves snake_case, también las anidadas, y deserializa sin distinguir mayúsculas. Así `plan_nutricional.creado` y `calendario.*` (Python) se leen igual en snake_case o en camelCase (`Integracion/EstiloDeNombresM7Tests`).
- **Ningún evento de integración depende de `DomainEvent.OccuredOn`**: `Joseco.DDD.Core` lo fija con `DateTime.Now` (hora local) y el paquete no se puede modificar. Las fechas de negocio de los eventos salen del `TimeProvider` inyectado (D7): `fechaCancelacion` es el día de negocio de La Paz (`DateOnly`, `yyyy-MM-dd`, `ZonaNegocio.Hoy`), y `fechaConfirmacion` y `fechaAnulacion` son instantes en UTC-4 (`-04:00`); la marca técnica `ocurrido_en` del outbox usa `DateTime.UtcNow`, y `procesado_en` y `fallido_en` salen del `TimeProvider` del relay.
- Un payload que viola el contrato (JSON ilegible o identificador obligatorio ausente) va a la DLQ sin reintento (§21.3).

### 9.4 Read models

**`PacienteConocido`** — réplica local de solo lectura, la única de este microservicio.

| Campo | Alimentado por | Para qué se usa |
|---|---|---|
| `PacienteId` | `paciente.registrado` (`pacienteId`) | Clave primaria; C1 |
| `Nombre` | `paciente.registrado` (`nombre`) | C16 — viaja en `servicio.contratado` |
| `NroIdentificacion` | `paciente.registrado` (`nroIdentificacion`) | C16 — requerido por RN-12 |
| `PlanId` | `plan_nutricional.creado` (`plan_id`) | Trazabilidad e idempotencia |
| `TienePlanActivo` | `plan_nutricional.creado` | C2 |
| `PlanFechaInicio` | `plan_nutricional.creado` (`fecha_inicio`) | **C4 — RN-01b** |
| `PlanDuracionDias` | `plan_nutricional.creado` (`duracion_dias`) | **C4 — RN-01b** |

**Por qué no se consulta al origen.** Acoplar el acto de cobrar a la disponibilidad de BC1 y BC2 por HTTP sería el peor momento posible para una dependencia síncrona (A4): si BC1 está caído, el personal comercial no puede facturar. Con la réplica, BC3 contrata mientras tenga los datos que ya recibió; si aún no llegaron, la respuesta es un error de negocio claro y accionable (`C1_PACIENTE_DESCONOCIDO`), no un tiempo de espera agotado.

**`PacienteConocido` no es un agregado.** No tiene invariantes de dominio, no pasa por `IRepository<T>` y se accede mediante `IPacienteConocidoStore`, que persiste directamente contra el `DbContext` con su propio `SaveChangesAsync`: no emite eventos de dominio y no necesita el `UnitOfWork`.

---

## 10. Diseño CQRS

Una **carpeta por caso de uso** en `Contratos.Application`, con el Command y su Handler juntos (arquitectura de referencia, A1). Las queries son la excepción declarada: el `record` de la query vive en `Application`, pero su `IRequestHandler` vive en **`Contratos.Infrastructure/Queries/`**, porque necesita LINQ y EF Core directos. Poner ese handler en `Application` obligaría a que la capa de casos de uso conociera EF Core, que es exactamente lo que la regla de dependencias prohíbe.

Consecuencia de composición que hay que tener presente al montar el contenedor: **MediatR escanea dos assemblies**, `Contratos.Application` (commands, políticas) y `Contratos.Infrastructure` (query handlers). Sin el segundo escaneo, toda consulta responde con `No handler registered`.

Toda consulta usa `AsNoTracking()` y devuelve **DTOs**, nunca entidades de dominio.

### 10.1 Commands

| Command | Handler | Agregado que toca | Invariantes que valida el handler |
|---|---|---|---|
| `CrearServicioCatalogoCommand` | `CrearServicioCatalogoCommandHandler` | `ServicioCatalogo` (crea) | C15 (un solo servicio activo por tipo; nombre y C18 los garantiza el dominio) |
| `ActualizarPrecioCommand` | `ActualizarPrecioCommandHandler` | `ServicioCatalogo` | Existencia del servicio (`SERVICIO_NO_ENCONTRADO`) |
| `DesactivarServicioCommand` | `DesactivarServicioCommandHandler` | `ServicioCatalogo` | Existencia del servicio |
| `ContratarServicioCommand` | `ContratarServicioCommandHandler` | `Contrato` (crea) + `Factura` (crea) + `ServicioCatalogo` (lee) | **C1, C2, C3, C4, C5, C9, C12** |
| `RegistrarPagoCommand` | `RegistrarPagoCommandHandler` | `Contrato` + `Factura` | **C13** (monto y moneda exactos), existencia de ambos |
| `RegistrarPagoControlCommand` | `RegistrarPagoControlCommandHandler` | `ControlAdicional` + `Factura` | Existencia de ambos |
| `CancelarContratoCommand` | `CancelarContratoCommandHandler` | `Contrato` + `Factura` | **C8** (la factura solo se anula si está `EMITIDA`) |
| `ProcesarPacienteRegistradoCommand` | `ProcesarPacienteRegistradoCommandHandler` | `PacienteConocido` (read model) | Idempotencia por `pacienteId` (§9.3) |
| `ProcesarPlanAsignadoCommand` | `ProcesarPlanAsignadoCommandHandler` | `PacienteConocido` (read model) | Idempotencia por `pacienteId + planId` (§9.3) |
| `ProcesarEvaluacionRegistradaCommand` | `ProcesarEvaluacionRegistradaCommandHandler` | `ControlAdicional` (crea) + `Factura` (crea) + `Contrato` (lee) + `ServicioCatalogo` (lee) | **C7, C10** |
| `ConfirmarContratoCateringCommand` | `ConfirmarContratoCateringCommandHandler` (`Application/Saga/`) | `Contrato` + `Factura` (crea, con el precio congelado en `Contrato.Servicio`) | **C5, C23**; sin efecto si el contrato es desconocido o no está pendiente |
| `AnularContratoCateringCommand` | `AnularContratoCateringCommandHandler` (`Application/Saga/`) | `Contrato` | **C23**; sin efecto si el contrato es desconocido o no está pendiente |
| `AnularContratosSinRespuestaCommand` | `AnularContratosSinRespuestaCommandHandler` (`Application/Saga/`) | `Contrato` | TIMEOUT de la saga (`Saga:TimeoutMinutos`); lo envía el proceso programado |
| `CompletarContratosVencidosCommand` | `CompletarContratosVencidosCommandHandler` (`Application/Contratos/`) | `Contrato` | **C12**; cierre diario |

**Entradas de cada command:**

| Command | Campos |
|---|---|
| `CrearServicioCatalogoCommand` | `Tipo` (`TipoServicio`), `Nombre`, `Precio` (decimal), `Moneda` |
| `ActualizarPrecioCommand` | `ServicioId`, `Precio`, `Moneda` |
| `DesactivarServicioCommand` | `ServicioId` |
| `ContratarServicioCommand` | `PacienteId`, `TipoServicio`, `FechaInicio?` |
| `RegistrarPagoCommand` | `ContratoId`, `Monto`, `Moneda`, `Referencia` |
| `RegistrarPagoControlCommand` | `ControlId` |
| `CancelarContratoCommand` | `ContratoId` |
| `ProcesarPacienteRegistradoCommand` | `PacienteId`, `Nombre`, `NroIdentificacion` |
| `ProcesarPlanAsignadoCommand` | `PacienteId`, `PlanId`, `FechaInicio`, `DuracionDias` |
| `ProcesarEvaluacionRegistradaCommand` | `PacienteId`, `EvaluacionId`, `Fecha`, `Tipo` |
| `ConfirmarContratoCateringCommand` | `ContratoId` |
| `AnularContratoCateringCommand` | `ContratoId`, `Motivo` (`MotivoAnulacion`), `Descripcion` |
| `AnularContratosSinRespuestaCommand`, `CompletarContratosVencidosCommand` | — (devuelven la cantidad de contratos tratados) |

**`ContratarServicioCommand` no recibe fechas para catering.** Recibe `PacienteId`, `TipoServicio` y una `FechaInicio` **opcional** que solo se usa para `EVALUACION` y `ASESORAMIENTO` —servicios puntuales, de un día, cuya vigencia por defecto empieza hoy—. Para `CATERING` la fecha se **ignora deliberadamente** y las fechas salen de la réplica del plan (C4). Es la traducción directa de RN-01b al contrato del comando: lo que no se puede enviar no se puede violar. Ignorarla en silencio, en vez de rechazar la petición, es lo correcto: no es un error del cliente, es que ese campo no aplica a ese tipo de servicio.

**`RegistrarPagoControlCommand` no lleva monto.** El importe de un control es el total de su factura, ya calculado; pedirlo abriría la puerta a un descuadre. El pago del contrato sí lo lleva, porque el cobro en mostrador se teclea, y por eso C13 lo contrasta contra el total de la factura antes de aceptarlo.

**`DesactivarServicioCommand` es idempotente.** Desactivar dos veces devuelve 200 sin efecto: `Desactivar()` no comprueba el estado previo. Un `DELETE` idempotente es lo que un cliente HTTP espera, y no hay ninguna invariante que proteger.

**Los tres commands `Procesar*` son adaptadores de entrada de los eventos del bus**, no casos de uso comerciales: los envían los manejadores de `Application/Integracion/Manejadores/` (§21.1). Viven en `Application/Integracion/`, separados de los casos de uso comerciales. Los commands de la saga y del proceso programado viven en `Application/Saga/` y `Application/Contratos/`.

### 10.2 Queries

Convención: el `record` de la query en `Application`, el `IRequestHandler` en `Infrastructure/Queries/`. Las lecturas van con `AsNoTracking()` y devuelven DTOs.

| Query | Handler (en `Infrastructure/Queries/`) | DTO que devuelve |
|---|---|---|
| `GetServiciosQuery(SoloActivos?)` | `GetServiciosHandler` | `ServicioDto[]`: `servicioId`, `tipo`, `nombre`, `precio`, `moneda`, `activo` |
| `GetContratosQuery(Desde, Hasta, Estado?)` | `GetContratosHandler` | `ContratoResumenDto[]`: `contratoId`, `pacienteId`, `tipoServicio`, `fechaContratacion`, `vigenciaFechaInicio`, `vigenciaFechaFin`, `estado` **derivado** |
| `GetContratoByIdQuery(ContratoId)` | `GetContratoByIdHandler` | `ContratoDetalleDto`: contrato + `ServicioContratadoDto` + `VigenciaDto` + `FacturaResumenDto` + `PagoDto?` |
| `GetFacturasByPacienteQuery(PacienteId)` | `GetFacturasByPacienteHandler` | `FacturaDto[]`: `facturaId`, `origen`, `referenciaId`, `fecha`, `subtotal`, `impuesto`, `total`, `moneda`, `estado` |
| `GetControlesByPacienteQuery(PacienteId)` | `GetControlesByPacienteHandler` | `ControlDto[]`: `controlId`, `evaluacionId`, `fecha`, `cobro`, `moneda`, `pagado`, `facturaId` |
| `GetServicioByIdQuery(ServicioId)` | `GetServicioByIdHandler` | `ServicioDto`: el recurso que devuelven crear, actualizar el precio y desactivar (A5) |
| `GetControlByIdQuery(ControlId)` | `GetControlByIdHandler` | `ControlDto`: el recurso que devuelve el pago de un control (A5) |

**`GetContratosQuery` filtra por estado derivado, no por la columna.** El período se filtra en SQL por `fecha_contratacion`; el estado se resuelve **en memoria** con `EstadoDerivado(hoy)` sobre el resultado, porque la columna `estado` puede decir `ACTIVO` en un contrato cuya vigencia ya pasó y que el proceso diario todavía no cerró (§5.7). Es una lista de análisis financiero acotada por fechas, no un listado masivo: el coste de materializar el rango es irrelevante y la alternativa —confiar en la columna— daría un informe incorrecto, que es el único resultado inaceptable para HU-23.

**`GetFacturasByPacienteQuery` devuelve las facturas de contratos y de controles juntas.** Para el paciente (HU-21) son todos sus gastos con la empresa; `origen` y `referenciaId` permiten distinguirlas. Un paciente sin facturas recibe **lista vacía y 200**, no 404: la ausencia de facturas es una respuesta legítima, no un recurso inexistente.

**Todos los query handlers convierten el `Guid` a su ID tipado en la primera línea** y comparan tipos completos dentro del `Where` (§14.4). `PacienteId.From(request.PacienteId)` fuera de la expresión LINQ, y luego `f.PacienteId == pacienteId`.

---

## 11. API REST

Convenciones (A5, D2): controllers **finos** que arman el command o la query y lo envían por MediatR; rutas en plural y minúsculas; **todo happy path devuelve `200 OK` con cuerpo JSON, incluidos los POST de creación** —no se usan `201 Created` ni `204 NoContent`—, y **toda escritura (creación o comando) devuelve el recurso tal como lo devuelve su lectura**; los errores los traduce el middleware una sola vez a partir del `Error.Type`. Cuerpos en camelCase, enums como string en mayúsculas y `DateOnly` como `YYYY-MM-DD` (`JsonStringEnumConverter` registrado en `AddJsonOptions` de `Program.cs`; sin él, un cuerpo con `"tipoServicio": "CATERING"` se rechazaría antes de llegar al handler). No hay CORS configurado. Detrás del gateway las rutas se ven como `/contratos/api/...`.

**Autenticación y roles (S2, S3, S8).** Todo endpoint exige JWT salvo `/health` (`FallbackPolicy` autenticada). Cada controller declara sus roles: `ContratosController` y `ControlesController` → `admin`; `PacientesController` → `admin` y `paciente`, con pertenencia (S4, §11.3); `ServiciosController` → lectura (`GET`) para `admin`, `nutricionista` y `paciente`, escritura solo `admin`. Un token con más de un `rol` no tiene ninguno (403).

**Salud (H2).** `GET /health`, anónimo, responde el JSON común `{"estado":"DISPONIBLE"|"NO_DISPONIBLE","componentes":[{"nombre":"baseDeDatos","estado":…},{"nombre":"broker","estado":…}]}` con 200 o 503 (§21.1). Es la única respuesta que no es un recurso de negocio.

**Formato del cuerpo de error, único para toda la API:**

```json
{ "codigo": "C3_CATERING_YA_ACTIVO", "mensaje": "El paciente ya tiene un contrato de catering activo y vigente." }
```

Lo produce `ExceptionHandlingMiddleware`, que **captura `DomainException` y, como única excepción nativa documentada, `ArgumentException` → 400 `VALOR_INVALIDO`** (§13.5), y mapea `Error.Type`: `Validation`, `Failure` y `NotFound` → 400 (D2: un id bien formado que no existe es un error de negocio; el 404 queda solo para un path inexistente), `Conflict` y `Problem` → 409. El resto de los casos (413, 415, concurrencia, base caída, bug) sale con el catálogo genérico de §13.4.

### 11.1 Catálogo de servicios — `api/servicios` (HU-20)

| Verbo | Ruta | Cuerpo | Respuesta | HTTP posibles |
|---|---|---|---|---|
| `POST` | `/api/servicios` | `{ "tipo": "CATERING", "nombre": "Catering de plan alimenticio", "precio": 4500.00, "moneda": "BOB" }` | `ServicioDto` | **200** · 400 `C15_SERVICIO_NOMBRE_REQUERIDO`, `C18_MONEY_MONTO_NEGATIVO`, `C18_MONEY_MONEDA_INVALIDA` · 409 `C15_SERVICIO_TIPO_YA_ACTIVO` |
| `GET` | `/api/servicios?activos=true` | — | `ServicioDto[]` | **200** |
| `PUT` | `/api/servicios/{id}/precio` | `{ "precio": 4950.00, "moneda": "BOB" }` | `ServicioDto` | **200** · 400 `C18_*`, `SERVICIO_NO_ENCONTRADO` · 409 `C15_SERVICIO_CATALOGO_INACTIVO` |
| `DELETE` | `/api/servicios/{id}` | — | `ServicioDto` (con `activo: false`) | **200** · 400 `SERVICIO_NO_ENCONTRADO` |

`DELETE` **desactiva, no borra**: los contratos ya emitidos conservan su copia del servicio y el histórico del catálogo no se pierde. Es idempotente. El servicio desactivado sigue apareciendo en `GET /api/servicios` sin filtro, con `activo: false`.

### 11.2 Contratos — `api/contratos` (HU-19, HU-23)

| Verbo | Ruta | Cuerpo | Respuesta | HTTP posibles |
|---|---|---|---|---|
| `POST` | `/api/contratos` | `{ "pacienteId": "…", "tipoServicio": "CATERING", "fechaInicio": null }` | `ContratoDetalleDto` | **200** · 400 `C1_PACIENTE_DESCONOCIDO`, `C2_SIN_PLAN_ACTIVO`, `C4_DURACION_INVALIDA`, `C9_SERVICIO_INACTIVO`, `CATALOGO_MAL_CONFIGURADO` · 409 `C3_CATERING_YA_ACTIVO`, `C12_CONTRATO_NO_COMPLETABLE` |
| `POST` | `/api/contratos/{id}/pago` | `{ "monto": 5085.00, "moneda": "BOB", "referencia": "REC-0001" }` | `ContratoDetalleDto` | **200** · 400 `C13_PAGO_NO_COINCIDE_CON_TOTAL`, `C20_PAGO_MONTO_INVALIDO`, `FACTURA_NO_ENCONTRADA`, `CONTRATO_NO_ENCONTRADO` · 409 `C6_ESTADO_FACTURA_INVALIDO`, `C13_PAGO_YA_REGISTRADO`, `C14_CONTRATO_ESTADO_INVALIDO` |
| `POST` | `/api/contratos/{id}/cancelar` | — | `ContratoDetalleDto` | **200** · 400 `FACTURA_NO_ENCONTRADA`, `CONTRATO_NO_ENCONTRADO` · 409 `C14_CONTRATO_NO_CANCELABLE` |
| `GET` | `/api/contratos?desde=2026-09-01&hasta=2026-09-30&estado=ACTIVO` | — | `ContratoResumenDto[]` | **200** · 400 `SOLICITUD_INVALIDA` (falta `desde` o `hasta`, o no es una fecha) |
| `GET` | `/api/contratos/{id}` | — | `ContratoDetalleDto` | **200** · 400 `FACTURA_NO_ENCONTRADA`, `CONTRATO_NO_ENCONTRADO` |

`fechaInicio` es opcional y **se ignora para `CATERING`** (C4). Para `EVALUACION` y `ASESORAMIENTO`, ausente significa hoy.

`desde` y `hasta` son **obligatorios** (`[BindRequired]`): si falta uno, o no es una fecha `aaaa-mm-dd`, la respuesta es 400 `SOLICITUD_INVALIDA` con el campo en el mensaje («El campo 'desde' no tiene un valor válido.»). Sin esa marca, el parámetro ausente se enlazaría como `DateOnly.MinValue` y la lista respondería 200 `[]`. `estado` es opcional.

El `estado` del query string se contrasta contra el **estado derivado**, no contra la columna: `estado=ACTIVO` devuelve solo los contratos realmente vigentes hoy, y un contrato cuya vigencia pasó aparece como `COMPLETADO` aunque en base figure `ACTIVO`.

### 11.3 Facturas y controles del paciente — `api/pacientes` y `api/controles` (HU-21, HU-22)

| Verbo | Ruta | Cuerpo | Respuesta | HTTP posibles |
|---|---|---|---|---|
| `GET` | `/api/pacientes/{pacienteId}/facturas` | — | `FacturaDto[]` | **200** (lista vacía si no tiene) · 403 `ACCESO_DENEGADO` |
| `GET` | `/api/pacientes/{pacienteId}/controles` | — | `ControlDto[]` | **200** (lista vacía si no tiene) · 403 `ACCESO_DENEGADO` |
| `POST` | `/api/controles/{id}/pago` | — (sin cuerpo) | `ControlDto` | **200** · 400 `FACTURA_NO_ENCONTRADA`, `CONTROL_NO_ENCONTRADO` · 409 `C6_ESTADO_FACTURA_INVALIDO`, `C21_CONTROL_YA_PAGADO` |

Los dos `GET` devuelven **lista vacía y 200**, nunca 404: la ausencia de facturas o controles es una respuesta legítima sobre un paciente que existe, no un recurso inexistente.

**Pertenencia (S4).** Con rol `paciente`, los dos `GET` solo responden si el claim `paciente_id` del token (lo emite el Gateway) es el `pacienteId` de la ruta; con otro paciente, sin claim o con un claim ilegible responden **403 `ACCESO_DENEGADO`**, antes de leer la base. `admin` lee cualquier paciente. La comprobación vive en `Contratos.WebApi/Seguridad/Pertenencia` (es autorización, no dominio). Lo prueba el flujo F8-Pertenencia.

`POST /api/controles/{id}/pago` **no lleva cuerpo**: el importe ya está calculado en la factura del control (§10.1).

### 11.4 Integración entrante

BC3 **no expone endpoints HTTP de integración**: los eventos de otros contextos llegan por RabbitMQ y los procesan los manejadores de `Application/Integracion/Manejadores/` (§9.2, §21). El único camino de entrada de un evento es el bus.

---

## 12. Flujos principales

Los tres flujos que se demuestran en la defensa. El segundo es el que sostiene RN-01b y RN-25; el tercero es el **camino negativo**.

### 12.1 Contratar `CATERING` con vigencia derivada del plan — HU-19, RN-01b, RN-05, RN-25, RN-26

```mermaid
sequenceDiagram
    autonumber
    actor PAC as Administrador
    participant API as ContratosController
    participant H as ContratarServicioCommandHandler
    participant RM as PacienteConocido<br/>read model
    participant CAT as ServicioCatalogo
    participant CON as Contrato
    participant FAC as Factura
    participant UOW as UnitOfWork
    participant PUB as IIntegrationEventPublisher

    PAC->>API: POST /api/contratos<br/>pacienteId + tipoServicio CATERING
    API->>H: ContratarServicioCommand

    H->>RM: GetByIdAsync pacienteId
    RM-->>H: PacienteConocido con PlanActivo
    Note over H: C1 satisfecha

    H->>CAT: GetByTipoAsync CATERING
    CAT-->>H: ServicioCatalogo activo
    Note over H: C9 satisfecha

    Note over H: C2 — TienePlanActivo y fechas del plan replicadas
    Note over H: RN-01b<br/>fechaInicio y duracionDias<br/>salen del plan, no del cliente
    H->>H: Vigencia.Desde fechaInicio duracionDias<br/>FechaFin = inicio + duracion menos 1

    H->>H: C12 — red de seguridad: cierra cateringes vencidos
    H->>CON: ExisteCateringActivoParaPacienteAsync
    CON-->>H: falso
    Note over H: C3 satisfecha (cuenta ACTIVO y PENDIENTE)

    H->>CAT: ObtenerServicioParaContrato
    CAT-->>H: Servicio con Money clonado
    Note over H: C15 — RN-26<br/>el precio queda congelado

    H->>CON: Contrato.ContratarCatering contratoId pacienteId servicio vigencia hoy
    Note over CON: C4 — 15 o 30 días<br/>C23 — nace PENDIENTE_CONFIRMACION<br/>sin factura
    CON-->>H: Contrato PENDIENTE_CONFIRMACION

    H->>UOW: CommitAsync
    UOW->>PUB: servicio.contratado al outbox<br/>con pacienteNombre de la réplica
    UOW-->>H: ok

    H-->>API: contratoId + facturaId null
    API-->>PAC: 200 OK

    Note over PUB: Saga, §21.4 — BC4 responde por el bus
    participant CONF as ConfirmarContratoCateringCommandHandler
    PUB-->>CONF: calendario.creado con contrato_id
    CONF->>FAC: Factura.Emitir lineas + pctImpuesto 13 + hoy
    Note over FAC: C11 — RN-25<br/>Subtotal 4500,00<br/>Impuesto 585,00<br/>Total 5085,00
    CONF->>CON: Contrato.Confirmar facturaId
    CONF->>UOW: CommitAsync
    UOW->>PUB: factura.emitida con monto 5085,00
    UOW->>PUB: contrato.confirmado
    Note over UOW: C5 — un solo SaveChanges<br/>contrato ACTIVO y factura o ninguno
```

**Para la defensa.** Tres cosas ocurren aquí que nadie puede deshacer: la vigencia se **derivó**, el precio se **copió** y el total se **calculó**, y en los tres casos el cliente HTTP no tuvo forma de aportar el dato. El catering se factura **al confirmarse**: la factura y el paso a `ACTIVO` entran en el mismo `SaveChanges`, y si BC4 rechaza el calendario (o no responde en 10 minutos) el contrato queda `ANULADO` sin factura que compensar. `EVALUACION` y `ASESORAMIENTO` siguen el camino corto: factura **antes** que el contrato, porque este necesita su `FacturaId`, y los dos en el mismo commit.

### 12.2 Control adicional automático al llegar `EvaluacionRegistrada` — HU-24, RN-06

```mermaid
sequenceDiagram
    autonumber
    participant BC1 as BC1 ms-pacientes
    participant API as EvaluacionRegistradaManejador
    participant H as ProcesarEvaluacionRegistradaCommandHandler
    participant CTRL as IControlAdicionalRepository
    participant CON as IContratoRepository
    participant CAT as IServicioCatalogoRepository
    participant FAC as Factura
    participant UOW as UnitOfWork

    BC1->>API: evaluacion.registrada por RabbitMQ<br/>tipo CONTROL, fecha 2026-10-20
    API->>H: ProcesarEvaluacionRegistradaCommand

    H->>CTRL: ExistePorEvaluacionAsync evaluacionId
    CTRL-->>H: falso
    Note over H: C10 — primera comprobación siempre

    Note over H: C7 primera condición<br/>tipo es CONTROL, puede haber cobro

    H->>CON: TieneCateringVigenteEnAsync pacienteId fecha
    CON-->>H: falso
    Note over H: C7 segunda condición — RN-06<br/>sin catering vigente, se cobra

    H->>CAT: GetByTipoAsync EVALUACION
    CAT-->>H: ServicioCatalogo precio 150,00 BOB

    H->>FAC: Factura.Emitir<br/>origen CONTROL_ADICIONAL, referencia ControlId
    Note over FAC: Subtotal 150,00<br/>Impuesto 19,50<br/>Total 169,50
    FAC-->>H: Factura EMITIDA

    H->>CTRL: AddAsync ControlAdicional cobro 150,00 pagado falso
    H->>UOW: CommitAsync
    Note over UOW: escribe factura.emitida en el outbox
    UOW-->>H: ok
    H-->>API: ok
    API-->>BC1: ack del mensaje

    rect rgb(232, 227, 211)
        Note over BC1,UOW: Reproceso del mismo evento — C10
        BC1->>API: el mismo evaluacionId otra vez
        API->>H: ProcesarEvaluacionRegistradaCommand
        H->>CTRL: ExistePorEvaluacionAsync evaluacionId
        CTRL-->>H: verdadero
        Note over H: retorna sin consultar<br/>la vigencia ni el catálogo
        H-->>API: sin efecto
        API-->>BC1: ack, un solo control y una sola factura
    end
```

**Para la defensa.** **C10 va primero** y no es casual: si el duplicado se detectara después de consultar la vigencia, el reproceso dependería de que esa vigencia no hubiera cambiado entre las dos entregas. Y la segunda condición de C7 es una **lectura binaria**: hay catering vigente o no lo hay; no se cuentan evaluaciones.

### 12.3 Camino negativo — segundo catering activo y cancelación de un contrato ya cobrado

```mermaid
sequenceDiagram
    autonumber
    actor COM as Personal comercial
    participant API as ContratosController
    participant H as ContratarServicioCommandHandler
    participant CON as IContratoRepository
    participant MID as ExceptionHandlingMiddleware

    Note over COM,MID: Caso A — C3 rechaza el segundo catering, RN-19

    COM->>API: POST /api/contratos tipoServicio CATERING
    API->>H: ContratarServicioCommand
    H->>H: C1 ok, C9 ok, C2 ok, C12 cierra vencidos
    H->>CON: ExisteCateringActivoParaPacienteAsync<br/>pacienteId, fechaInicio del plan
    CON-->>H: verdadero, ya hay uno vigente
    H-->>MID: DomainException C3_CATERING_YA_ACTIVO<br/>ErrorType Conflict
    MID-->>COM: 409 codigo C3_CATERING_YA_ACTIVO<br/>mensaje El paciente ya tiene un contrato<br/>de catering activo y vigente
    Note over CON: no se escribió nada<br/>ni contrato ni factura

    Note over COM,MID: Caso B — C8 conserva la factura ya pagada

    COM->>API: POST /api/contratos/{id}/cancelar
    API->>H: CancelarContratoCommandHandler
    H->>CON: GetByIdAsync contratoId
    CON-->>H: Contrato ACTIVO con factura PAGADA
    H->>H: Contrato.Cancelar, pasa a CANCELADO
    H->>H: Factura.Estado es PAGADA, no es EMITIDA
    Note over H: C8 — no se llama a Anular<br/>revertir un cobro exige nota de crédito
    H-->>API: ok
    API-->>COM: 200 OK, contrato CANCELADO<br/>factura sigue PAGADA
```

**Para la defensa.** El caso A muestra que una invariante de orquestación produce el HTTP correcto sin que el controller compruebe nada: el handler lanza `DomainException` y el middleware traduce `Conflict` a 409 una sola vez. El caso B muestra lo contraintuitivo: cancelar **no** siempre anula.

| Estado de la factura al cancelar | Resultado |
|---|---|
| `EMITIDA` | Contrato `CANCELADO`, factura `ANULADA` |
| `PAGADA` | Contrato `CANCELADO`, **factura sigue `PAGADA`** |
| `ANULADA` | Contrato `CANCELADO`, factura sin cambios |


---

## 13. Catálogo de errores

Nomenclatura `<INVARIANTE>_<SLUG_EN_MAYUSCULAS>`: **un código, un caso**. Todos se lanzan como `DomainException(Error)`; el middleware traduce `Error.Type` a HTTP una sola vez. Los mensajes van en español, con tilde y accionables. Los genéricos (§13.4) son los del catálogo genérico (D2.1), idénticos en todos los servicios. La política sobre excepciones nativas, `TryParse` y `ErrorType` por capa está en §13.5.

### 13.1 Errores de invariantes numeradas

| Código | Mensaje | `ErrorType` | HTTP | Dónde se lanza | Invariante |
|---|---|---|---|---|---|
| `C1_PACIENTE_DESCONOCIDO` | «El paciente no está registrado en este microservicio: el evento PacienteRegistrado de Pacientes todavía no llegó.» | `Validation` | 400 | `ContratarServicioCommandHandler` — Application | C1. El paciente del cuerpo es una réplica de BC1 que puede no haber llegado todavía: D2 admite en ese caso un código de invariante en lugar de `PACIENTE_NO_ENCONTRADO` |
| `C2_SIN_PLAN_ACTIVO` | «El paciente no tiene un plan alimenticio activo: primero debe contratarse el asesoramiento y activarse el plan.» | `Validation` | 400 | `ContratarServicioCommandHandler` — Application | C2 |
| `C3_CATERING_YA_ACTIVO` | «El paciente ya tiene un contrato de catering activo y vigente.» | `Conflict` | 409 | `ContratarServicioCommandHandler` — Application | C3 |
| `C4_DURACION_INVALIDA` | «La duración del plan alimenticio debe ser de 15 o 30 días.» | `Validation` | 400 | `Contrato.ContratarCatering` — **Domain** | C4 |
| `C6_ESTADO_FACTURA_INVALIDO` | «La factura debe estar en estado EMITIDA para realizar esta operación.» | `Conflict` | 409 | `Factura.MarcarPagada`, `Factura.Anular` — **Domain** | C6 |
| `C9_SERVICIO_INACTIVO` | «No se puede contratar un servicio inactivo en el catálogo.» | `Validation` | 400 | `ContratarServicioCommandHandler` — Application | C9 |
| `C11_FACTURA_SIN_LINEAS` | «La factura debe tener al menos una línea.» | `Validation` | 400 | `Factura.Emitir` — **Domain** | C11 |
| `C11_PORCENTAJE_IMPUESTO_INVALIDO` | «El porcentaje de impuesto debe estar entre 0 y 100.» | `Validation` | 400 | `Factura.Emitir` — **Domain** | C11 |
| `C12_CONTRATO_NO_COMPLETABLE` | «Solo se completa un contrato ACTIVO cuya vigencia ya terminó.» | `Conflict` | 409 | `Contrato.Completar` — **Domain** | C12 |
| `C13_PAGO_NO_COINCIDE_CON_TOTAL` | «El pago debe cubrir exactamente el total de la factura, en su misma moneda: no hay pagos parciales.» | `Validation` | 400 | `RegistrarPagoCommandHandler` — Application | C13 |
| `C13_PAGO_YA_REGISTRADO` | «El contrato ya tiene un pago registrado.» | `Conflict` | 409 | `Contrato.RegistrarPago` — **Domain** | C13 |
| `C14_CONTRATO_ESTADO_INVALIDO` | «El contrato debe estar en estado ACTIVO para realizar esta operación.» | `Conflict` | 409 | `Contrato.RegistrarPago` — **Domain**; `RegistrarPagoCommandHandler` si el contrato aún no tiene factura | C14 |
| `C14_CONTRATO_NO_CANCELABLE` | «Solo se puede cancelar un contrato en estado ACTIVO.» | `Conflict` | 409 | `Contrato.Cancelar` — **Domain**; `CancelarContratoCommandHandler` si el contrato aún no tiene factura | C14 |
| `C15_SERVICIO_NOMBRE_REQUERIDO` | «El nombre del servicio del catálogo es obligatorio.» | `Validation` | 400 | `ServicioCatalogo.Crear`, `Servicio` — **Domain** | C15 |
| `C15_SERVICIO_CATALOGO_INACTIVO` | «No se puede actualizar el precio de un servicio inactivo.» | `Conflict` | 409 | `ServicioCatalogo.ActualizarPrecio` — **Domain** | C15 |
| `C15_SERVICIO_TIPO_YA_ACTIVO` | «Ya existe un servicio activo de este tipo en el catálogo. Desactívelo o actualice su precio.» | `Conflict` | 409 | `CrearServicioCatalogoCommandHandler` — **Application** (respaldo: `ux_servicios_catalogo_tipo_activo`) | C15 |
| `C17_VIGENCIA_FECHAS_INVALIDAS` | «La fecha de fin no puede ser anterior a la fecha de inicio.» | `Validation` | 400 | `Vigencia` — **Domain** | C17 |
| `C17_VIGENCIA_DURACION_INCOHERENTE` | «La duración en días no coincide con el rango de fechas.» | `Validation` | 400 | `Vigencia` — **Domain** | C17 |
| `C18_MONEY_MONTO_NEGATIVO` | «El monto no puede ser negativo.» | `Validation` | 400 | `Money` — **Domain** | C18 |
| `C18_MONEY_MONEDA_INVALIDA` | «La moneda debe ser BOB o USD.» | `Validation` | 400 | `Money` — **Domain** | C18 |
| `C18_MONEY_MONEDAS_INCOMPATIBLES` | «No se pueden sumar montos de monedas distintas.» | `Validation` | 400 | `Money.Sumar` — **Domain** | C18 |
| `C19_LINEA_CONCEPTO_REQUERIDO` | «El concepto de la línea de factura es obligatorio.» | `Validation` | 400 | `LineaFactura` — **Domain** | C19 |
| `C19_LINEA_CANTIDAD_INVALIDA` | «La cantidad debe ser mayor a cero.» | `Validation` | 400 | `LineaFactura` — **Domain** | C19 |
| `C20_PAGO_MONTO_INVALIDO` | «El monto del pago debe ser mayor a cero.» | `Validation` | 400 | `Pago` — **Domain** | C20 |
| `C21_CONTROL_COBRO_INVALIDO` | «El cobro del control adicional debe ser mayor a cero.» | `Validation` | 400 | `ControlAdicional.Generar` — **Domain** | C21 |
| `C21_CONTROL_YA_PAGADO` | «El control adicional ya fue pagado.» | `Conflict` | 409 | `ControlAdicional.MarcarPagado` — **Domain** | C21 |
| `C23_CATERING_REQUIERE_CONFIRMACION` | «Un contrato de catering nace pendiente de confirmación: se factura al confirmarse el calendario.» | `Validation` | 400 | `Contrato.Contratar` — **Domain** | C23 |
| `C23_SERVICIO_NO_ES_CATERING` | «Solo un servicio de catering pasa por la confirmación del calendario.» | `Validation` | 400 | `Contrato.ContratarCatering` — **Domain** | C23 |
| `C23_CONTRATO_NO_CONFIRMABLE` | «Solo se confirma un contrato en estado PENDIENTE_CONFIRMACION.» | `Conflict` | 409 | `Contrato.Confirmar` — **Domain** | C23 |
| `C23_CONTRATO_NO_ANULABLE` | «Solo se anula un contrato en estado PENDIENTE_CONFIRMACION.» | `Conflict` | 409 | `Contrato.Anular` — **Domain** | C23 |

C5, C7, C8 y C10 **no tienen error**: C5 es una garantía estructural que se rompe fallando el commit entero, y C7, C8 y C10 son ramas condicionales cuyo camino «no hacer nada» responde 200.

### 13.2 Errores de búsqueda y de lectura

| Código | Mensaje | `ErrorType` | HTTP | Dónde se lanza | Invariante |
|---|---|---|---|---|---|
| `CONTRATO_NO_ENCONTRADO` | «No existe un contrato con el identificador indicado.» | `NotFound` | 400 | `RegistrarPagoCommandHandler`, `CancelarContratoCommandHandler`, `GetContratoByIdHandler` | — |
| `CONTROL_NO_ENCONTRADO` | «No existe un control adicional con el identificador indicado.» | `NotFound` | 400 | `RegistrarPagoControlCommandHandler` | — |
| `SERVICIO_NO_ENCONTRADO` | «No existe un servicio del catálogo con el identificador indicado.» | `NotFound` | 400 | `ActualizarPrecioCommandHandler`, `DesactivarServicioCommandHandler`, `GetServicioByIdHandler` | — |
| `FACTURA_NO_ENCONTRADA` | «No aparece la factura referenciada por este contrato o control; esto no debería ocurrir.» | `Failure` | 400 | Handlers de pago, cancelación y detalle | — |
| `CATALOGO_MAL_CONFIGURADO` | «El catálogo no tiene configurado un servicio activo para este tipo. Contacte al administrador.» | `Failure` | 400 | `ContratarServicioCommandHandler`, `ProcesarEvaluacionRegistradaCommandHandler` | — |
| `PACIENTE_SIN_REPLICA` | «El paciente no está en la réplica PacienteConocido al publicar el evento de integración; esto no debería ocurrir.» | `Failure` | 400 | `PublicarServicioContratadoHandler` | C16 |

### 13.3 Errores de Value Object

| Código | Mensaje | `ErrorType` | HTTP | Dónde se lanza | Invariante |
|---|---|---|---|---|---|
| `ID_INVALIDO` | «El identificador '{campo}' no tiene un formato válido.» (catálogo genérico, D2.1) | `Validation` | 400 | `TypedIdValidator.ValidarNoVacio`, invocado desde todo `*.From(Guid)` con el nombre del campo | C22 |

Los demás errores de VO —`C17_*`, `C18_*`, `C19_*`, `C20_*` y `C15_SERVICIO_NOMBRE_REQUERIDO` cuando lo lanza `Servicio`— están en §13.1 junto a su invariante, porque cada uno implementa una invariante numerada y separarlos rompería la lectura de la tabla.

### 13.4 Errores HTTP y de infraestructura (D2, D2.1)

Todo error responde el mismo cuerpo `{ "codigo": "...", "mensaje": "..." }` (D2) y **ninguna entrada realista del cliente produce un 500**. Los casos que no son de negocio usan el **catálogo genérico común** (D2.1): mismo código y mismo mensaje en todos los servicios, definidos una sola vez en `WebApi/Middleware/ErroresGenericos.cs`. Los escribe un único `RespuestasDeError`, usado por `ExceptionHandlingMiddleware`, los eventos de `JwtBearer`, `InvalidModelStateResponseFactory`, `UseStatusCodePages` y la pertenencia de `PacientesController`. Lo prueban F6-Errores y `MiddlewareDeErroresTests`.

| Código | HTTP | Cuándo | Mensaje |
|---|---|---|---|
| `SOLICITUD_INVALIDA` | 400 | JSON mal formado, enum desconocido o fecha que no se pueden leer (binding) | «El campo '{campo}' no tiene un valor válido.» o «La solicitud no es válida.» |
| `ID_INVALIDO` | 400 | Id de ruta o de query que no es un `Guid`, o `Guid.Empty` (C22) | «El identificador '{campo}' no tiene un formato válido.» |
| `VALOR_INVALIDO` | 400 | `ArgumentException` del núcleo (§13.5) | «Un valor de la solicitud no es válido.» |
| `DATO_FUERA_DE_RANGO` | 400 | Texto o número que excede la columna | «Un valor de la solicitud excede la longitud o el rango permitido.» |
| `NO_AUTENTICADO` | 401 | Falta el token o no es válido | «Se requiere un token válido emitido por el API Gateway.» |
| `ACCESO_DENEGADO` | 403 | El rol no permite la operación, el token trae más de un `rol`, o con rol `paciente` el recurso es de otro paciente o el token no trae `paciente_id` (S4, §11.3). Un solo código para toda denegación en el sistema (D2.1) | «No tiene permiso para realizar esta operación.» |
| `RECURSO_NO_ENCONTRADO` | 404 | **Solo** un path que no existe (A5) | «El recurso solicitado no existe.» |
| `METODO_NO_PERMITIDO` | 405 | El método HTTP no aplica al recurso | «El método HTTP no está permitido en este recurso.» |
| `SOLICITUD_DEMASIADO_GRANDE` | 413 | El cuerpo supera el límite de Kestrel o del lector de formularios | «La solicitud supera el tamaño máximo permitido.» |
| `TIPO_DE_CONTENIDO_NO_SOPORTADO` | 415 | Content-Type distinto de JSON | «El tipo de contenido de la solicitud no está soportado.» |
| `CONFLICTO_DE_DATOS` | 409 | Violación de un índice único o de una FK | «La operación entra en conflicto con datos existentes.» |
| `CONFLICTO_DE_CONCURRENCIA` | 409 | Token de concurrencia (`xmin`, carrera de la saga) | «El recurso fue modificado por otra operación. Consúltelo de nuevo e intente otra vez.» |
| `C3_CATERING_YA_ACTIVO` | 409 | Carrera contra `ux_contratos_catering_activo_por_paciente`: mismo código que la comprobación previa | el del catálogo §13.1 |
| `SERVICIO_NO_DISPONIBLE` | 503 | La base no responde (el cliente puede reintentar) | «El servicio no está disponible en este momento. Intente nuevamente en unos segundos.» |
| `ERROR_INTERNO` | 500 | Solo un bug real del servidor | «Ocurrió un error interno. Intente nuevamente o contacte al administrador.» |

`ErrorType.NotFound` sale como **400** y `ErrorType.Problem` como **409**, nunca 404 ni 422 (D2, D2.1).

### 13.5 `ErrorType`, excepciones nativas y `TryParse`

**`ErrorType` según la capa que lo produce.** `Domain` solo usa `Validation` y `Conflict`. `Application` añade `NotFound` cuando el identificador faltante lo proporcionó el cliente HTTP (`CONTRATO_NO_ENCONTRADO`, `CONTROL_NO_ENCONTRADO`, `SERVICIO_NO_ENCONTRADO`) y `Failure` cuando es una referencia interna que el sistema debería garantizar (`FACTURA_NO_ENCONTRADA`, `CATALOGO_MAL_CONFIGURADO`, `PACIENTE_SIN_REPLICA`). Los dos salen como 400 (A5), **nunca como 500**. El tipo se decide en cada uso, nunca se copia de un código parecido: `C15_SERVICIO_NOMBRE_REQUERIDO` es `Validation` porque lo lanza el agregado sobre una precondición del comando, y `SERVICIO_NO_ENCONTRADO` es `NotFound` porque lo lanza `Application` al buscar la raíz por repositorio.

**Errores de `Joseco.DDD.Core`.** No existe `Error.Validation(...)`: se construye `new Error(codigo, mensaje, ErrorType.X, args)`. Los agregados **lanzan** `DomainException(Error)`; no devuelven `Result`.

**Excepciones nativas de .NET.** Ninguna llega al cliente ni sale de `Domain`. La única que el middleware traduce es `ArgumentException` → 400 `VALOR_INVALIDO`, y existe por una razón concreta: `Entity(Guid id)` del núcleo lanza `ArgumentException` con `Guid.Empty` y el paquete no se puede modificar. Para que esa rama no tenga que actuar sobre código propio, **ningún `Guid` externo llega al constructor de un agregado**: los ids de las raíces se generan con `Guid.NewGuid()` dentro de los factories y los ids tipados validan en `From(Guid)` (C22, `ID_INVALIDO`). Cualquier otra excepción es un bug y sale como 500 `ERROR_INTERNO` con mensaje fijo, nunca con el texto de la excepción.

**Nunca `Parse`, siempre `TryParse`.** Ninguna conversión de texto a enum, número, `Guid` o fecha —binding de un DTO, mapeo de un evento entrante, lectura de configuración— puede lanzar una excepción nativa: `Enum.Parse<T>(...)` sin guarda devolvería 500 donde debía devolver 400. Los enums del cuerpo los resuelve `JsonStringEnumConverter` (un valor desconocido sale como 400 `SOLICITUD_INVALIDA`); la conversión fallida dentro del código lanza `DomainException` con código de catálogo. Por el bus, un payload ilegible no es un error de catálogo: va a la DLQ (§21.3).

**La configuración de arranque puede fallar rápido (D2).** La regla de `TryParse` rige para la entrada de una petición y de un evento, donde un valor inválido debe responder 400 o ir a la DLQ. La configuración que se lee al arrancar —`ServiceDiscovery:Port` con `GetValue<int?>` en `ServiceRegistration.cs` y `Database:MigrarAlArrancar` en `Program.cs`— puede lanzar una excepción y detener el arranque si su valor no se puede convertir, igual que la ausencia de `Jwt:Secret` (§17.2): un servicio mal configurado no debe quedar en marcha.

---

## 14. Persistencia

PostgreSQL 16, base `contratos_db`, EF Core 10 con `Npgsql.EntityFrameworkCore.PostgreSQL`. Cadena de conexión `Host=localhost;Port=5432;Database=contratos_db;Username=postgres;Password=postgres`, bajo la clave `ConnectionStrings:ContratosDatabase`. Las migraciones se aplican **automáticamente al arrancar en `Development` o con `Database:MigrarAlArrancar=true`** (el contenedor corre en `Production`), resolviendo el `DbContext` desde un scope antes de configurar el pipeline HTTP (§14.6).

### 14.1 Diagrama entidad-relación

```mermaid
erDiagram
    servicios_catalogo {
        uuid id PK
        varchar_20 tipo
        text nombre
        numeric precio_monto
        varchar_3 precio_moneda
        boolean activo
    }

    contratos {
        uuid id PK
        uuid paciente_id
        uuid factura_id "referencia entre agregados, sin FK"
        date fecha_contratacion
        varchar_30 estado
        varchar_20 servicio_tipo
        text servicio_nombre
        numeric servicio_precio_monto
        varchar_3 servicio_precio_moneda
        date vigencia_fecha_inicio
        date vigencia_fecha_fin
        integer vigencia_duracion_dias
        date pago_fecha "nullable"
        numeric pago_monto "nullable"
        varchar_3 pago_moneda "nullable"
        varchar_200 pago_referencia "nullable"
    }

    facturas {
        uuid id PK
        uuid paciente_id
        varchar_20 origen
        uuid referencia_id "contrato_id o control_id segun origen"
        date fecha
        varchar_20 estado
        numeric subtotal_monto
        varchar_3 subtotal_moneda
        numeric impuesto_monto
        varchar_3 impuesto_moneda
        numeric total_monto
        varchar_3 total_moneda
    }

    factura_lineas {
        uuid id PK
        uuid factura_id FK
        text concepto
        integer cantidad
        numeric precio_unitario_monto
        varchar_3 precio_unitario_moneda
    }

    controles_adicionales {
        uuid id PK
        uuid paciente_id
        uuid evaluacion_id UK
        uuid factura_id "referencia entre agregados, sin FK"
        date fecha
        numeric cobro_monto
        varchar_3 cobro_moneda
        boolean pagado
    }

    pacientes_conocidos {
        uuid paciente_id PK
        text nombre
        text nro_identificacion
        uuid plan_id "nullable"
        boolean tiene_plan_activo
        date plan_fecha_inicio "nullable"
        integer plan_duracion_dias "nullable"
    }

    facturas ||--|{ factura_lineas : "contiene 1..N — unica FK real"
    servicios_catalogo ||..o{ contratos : "copia precio al contratar, sin FK"
    contratos ||..|| facturas : "factura_id, sin FK"
    controles_adicionales ||..|| facturas : "factura_id, sin FK"
    pacientes_conocidos ||..o{ contratos : "paciente_id, sin FK"
    pacientes_conocidos ||..o{ controles_adicionales : "paciente_id, sin FK"
```

**Solo hay una clave foránea real en toda la base: `factura_lineas.factura_id`.** Es la única relación que vive **dentro** de un agregado, y ahí la integridad referencial física es correcta y deseable. Todas las demás flechas del diagrama son referencias **entre** agregados —o hacia un agregado de otro bounded context, como `paciente_id`— y se materializan como columnas `uuid` sin restricción: una FK entre agregados obligaría a cargarlos juntos y convertiría dos límites transaccionales en uno.

### 14.2 Tablas

#### `servicios_catalogo` — agregado `ServicioCatalogo`

| Columna | Tipo SQL | Nulable | Comentario |
|---|---|---|---|
| `id` | `uuid` | No (PK) | `ValueGeneratedNever()`. La clave es `ServicioId` (`ServicioCatalogoId` con `ValueConverter`); el `Id` heredado de `Entity` se ignora (`builder.Ignore(s => s.Id)`), igual que en los demás agregados y en `LineaFactura` |
| `tipo` | `character varying(20)` | No | `TipoServicio` con `HasConversion<string>()` |
| `nombre` | `text` | No | |
| `precio_monto` | `numeric(18,2)` | No | `OwnsOne(PrecioVigente)` → `Money.Monto` |
| `precio_moneda` | `character varying(3)` | No | `OwnsOne(PrecioVigente)` → `Money.Moneda`, código ISO en mayúsculas |
| `activo` | `boolean` | No | `Desactivar()` lo pone en `false`; no hay borrado físico |

#### `contratos` — agregado `Contrato`

| Columna | Tipo SQL | Nulable | Comentario |
|---|---|---|---|
| `id` | `uuid` | No (PK) | `ValueGeneratedNever()` |
| `paciente_id` | `uuid` | No | `ValueConverter` de `PacienteId`. Agregado de BC1: sin FK |
| `factura_id` | `uuid` | **Sí** | `ValueConverter` de `FacturaId`. **Referencia entre agregados: sin FK.** Nulo solo en un catering `PENDIENTE_CONFIRMACION` o `ANULADO`; todo contrato `ACTIVO`, `CANCELADO` o `COMPLETADO` la tiene (C5) |
| `fecha_contratacion` | `date` | No | Sellada por el agregado en `Contratar` / `ContratarCatering` con el «hoy» de La Paz (D7) |
| `estado` | `character varying(30)` | No | `EstadoContrato` como string (`PENDIENTE_CONFIRMACION` tiene 22 caracteres). Puede decir `ACTIVO` en un contrato vencido hasta que corre el proceso diario (§5.7) |
| `xmin` | `xid` (columna de sistema) | No | Token de concurrencia (`IsRowVersion`): detecta la carrera entre la respuesta de la saga y el TIMEOUT (§7.1). No se crea: PostgreSQL la tiene en toda tabla |
| `servicio_tipo` | `character varying(20)` | No | `OwnsOne(Servicio)` → `Tipo`. **Nombre explícito en minúsculas porque el índice filtrado lo referencia** |
| `servicio_nombre` | `text` | No | `OwnsOne(Servicio)` → `Nombre` |
| `servicio_precio_monto` | `numeric(18,2)` | No | `OwnsOne(Servicio)` → `OwnsOne(Money)`. **Es el precio congelado de RN-26** |
| `servicio_precio_moneda` | `character varying(3)` | No | idem |
| `vigencia_fecha_inicio` | `date` | No | `OwnsOne(Vigencia)`. Para catering, la del plan (RN-01b) |
| `vigencia_fecha_fin` | `date` | No | `OwnsOne(Vigencia)`. Siempre `inicio + duracion − 1` |
| `vigencia_duracion_dias` | `integer` | No | `OwnsOne(Vigencia)`. Se persisten los tres campos aunque uno sea derivable: reconstruir el VO exige que su constructor valide la coherencia de los tres |
| `pago_fecha` | `date` | **Sí** | `OwnsOne(Pago)` opcional. Las cuatro columnas de pago en `null` significan «sin pago» |
| `pago_monto` | `numeric(18,2)` | **Sí** | `OwnsOne(Pago)` → `OwnsOne(Money)` |
| `pago_moneda` | `character varying(3)` | **Sí** | idem |
| `pago_referencia` | `character varying(200)` | **Sí** | Cadena vacía, nunca `null`, cuando hay pago sin referencia (C20) |
| `fecha_creacion`, `fecha_modificacion` | `timestamp with time zone` | No | Auditoría (D8, ver «Fechas de auditoría» al final de §14.2) |

#### `facturas` — agregado `Factura`

| Columna | Tipo SQL | Nulable | Comentario |
|---|---|---|---|
| `id` | `uuid` | No (PK) | `ValueGeneratedNever()` |
| `paciente_id` | `uuid` | No | `ValueConverter` de `PacienteId` |
| `origen` | `character varying(20)` | No | `OrigenFactura` como string. **Desambigua `referencia_id`** |
| `referencia_id` | `uuid` | No | `Guid` crudo: `ContratoId` si `origen = CONTRATACION`, `ControlId` si `CONTROL_ADICIONAL` (§5.7) |
| `fecha` | `date` | No | Sellada por el agregado en `Emitir` |
| `estado` | `character varying(20)` | No | `EstadoFactura` como string |
| `subtotal_monto` / `subtotal_moneda` | `numeric(18,2)` / `character varying(3)` | No | `OwnsOne(Money)`. **Calculado** (C11) |
| `impuesto_monto` / `impuesto_moneda` | `numeric(18,2)` / `character varying(3)` | No | `OwnsOne(Money)`. **Calculado** |
| `total_monto` / `total_moneda` | `numeric(18,2)` / `character varying(3)` | No | `OwnsOne(Money)`. **Calculado**. Es el `monto` de `FacturaEmitida` |

La tasa de impuesto aplicada **no se persiste como columna**: es un dato de configuración del momento de emisión, y los tres importes ya guardados lo hacen reconstruible (`pct = impuesto / subtotal × 100`). Persistirla añadiría una columna que ninguna consulta usa.

#### `factura_lineas` — entidad hija `LineaFactura`

| Columna | Tipo SQL | Nulable | Comentario |
|---|---|---|---|
| `id` | `uuid` | No (PK) | `LineaFacturaId`, `ValueGeneratedNever()` (§14.4) |
| `factura_id` | `uuid` | No (FK → `facturas.id`) | **Única FK real de la base**: vive dentro del agregado. `OnDelete: Cascade` |
| `concepto` | `text` | No | |
| `cantidad` | `integer` | No | Siempre > 0 (C19) |
| `precio_unitario_monto` | `numeric(18,2)` | No | `OwnsOne(Money)` anidado en la entidad hija |
| `precio_unitario_moneda` | `character varying(3)` | No | idem |

**`Subtotal` no se persiste**: `builder.Ignore(l => l.Subtotal)`. Es `Cantidad × PrecioUnitario`, se calcula siempre (C19). Persistirlo permitiría que la fila dijera un subtotal distinto del producto de sus propias columnas.

#### `controles_adicionales` — agregado `ControlAdicional`

| Columna | Tipo SQL | Nulable | Comentario |
|---|---|---|---|
| `id` | `uuid` | No (PK) | `ValueGeneratedNever()` |
| `paciente_id` | `uuid` | No | `ValueConverter` de `PacienteId` |
| `evaluacion_id` | `uuid` | No | `ValueConverter` de `EvaluacionId`. **Clave de idempotencia (C10)**, con índice único |
| `factura_id` | `uuid` | No | `ValueConverter` de `FacturaId`. Referencia entre agregados, sin FK. Nunca nulo: la factura se emite en el mismo commit |
| `fecha` | `date` | No | Fecha de la evaluación que lo originó, no la de creación |
| `cobro_monto` / `cobro_moneda` | `numeric(18,2)` / `character varying(3)` | No | `OwnsOne(Money)`. Copia del precio vigente de `EVALUACION` |
| `pagado` | `boolean` | No | Nace en `false` (C21) |

#### `pacientes_conocidos` — read model `PacienteConocido`

| Columna | Tipo SQL | Nulable | Comentario |
|---|---|---|---|
| `paciente_id` | `uuid` | No (PK) | `ValueConverter` de `PacienteId`, `ValueGeneratedNever()`. La PK es lo que hace idempotente el upsert |
| `nombre` | `text` | No | Cadena vacía si `plan_nutricional.creado` llegó primero (§9.3) |
| `nro_identificacion` | `text` | No | idem |
| `plan_id` | `uuid` | **Sí** | Nulo hasta el primer `plan_nutricional.creado` |
| `tiene_plan_activo` | `boolean` | No | `false` por defecto |
| `plan_fecha_inicio` | `date` | **Sí** | Nulo hasta el primer plan. **Insumo de RN-01b** |
| `plan_duracion_dias` | `integer` | **Sí** | idem |

No es un agregado: no tiene `IRepository<T>`, no emite eventos y se persiste con su propio `SaveChangesAsync` desde `IPacienteConocidoStore`.

#### `outbox_messages` y `eventos_procesados` — mensajería (M4, M5)

| Tabla | Columna | Tipo | Comentario |
|---|---|---|---|
| `outbox_messages` | `id` | `uuid` (PK) | `ValueGeneratedNever()`; es el `message_id` del evento publicado |
| | `tipo`, `routing_key` | `varchar(200)` | Nombre del tipo y routing key del evento |
| | `payload` | `text` | JSON camelCase del evento (§9.3) |
| | `ocurrido_en`, `procesado_en` | `timestamp` / `timestamp` nulable | `procesado_en` lo fija el relay al confirmar la publicación |
| | `intentos`, `ultimo_error` | `integer` (`DEFAULT 0`) / `varchar(500)` nulable | Fallos de publicación con el broker disponible y el último mensaje de error |
| | `fallido_en` | `timestamp` nulable | El relay la fija al llegar a 10 intentos: la fila se aparta y deja de bloquear la cola. Índice sobre `(procesado_en, fallido_en, ocurrido_en)` |
| | `correlation_id` | `varchar(64)` nulable | H3: id de correlación de la operación que escribió la fila (petición, mensaje consumido o ejecución del job; sin contexto, uno nuevo). El relay lo publica como propiedad AMQP `correlation_id`. Nulo solo en filas anteriores a la migración `AgregarCorrelationIdAlOutbox`, que salen con su `message_id` |
| `eventos_procesados` | `message_id` | `varchar(100)` (PK) | Inbox: un `message_id` ya procesado no se vuelve a aplicar |
| | `routing_key` | `varchar(200)` | |
| | `payload` | `text` | |
| | `recibido_en` | `timestamp` | Auditoría del inbox |

**Fechas de auditoría (D8).** `servicios_catalogo`, `contratos`, `facturas`, `factura_lineas`, `controles_adicionales` y `pacientes_conocidos` tienen `fecha_creacion` y `fecha_modificacion` (`timestamptz`, `NOT NULL`, `DEFAULT now()`). Las propiedades son `private set` en los agregados e `init` en el read model, y las fija `Auditoria.Aplicar` dentro de `ContratosDbContext.SaveChanges` con el `TimeProvider` inyectado (D7): al insertar, las dos; al modificar, solo la segunda. **Un cambio en un objeto de valor owned cuenta como modificación del dueño**: `RegistrarPago` solo asigna `Contrato.Pago` y `ActualizarPrecio` solo cambia `ServicioCatalogo.PrecioVigente`, y sin esa regla la fecha no se movería (lo prueba F7-Auditoria). Las consultas las devuelven en UTC-4 (`ZonaNegocio.EnZona`, `-04:00`). La migración `SagaCateringYFechasDeAuditoria` solo agrega columnas: las filas que ya existían toman `now()` del momento de migrar. El inbox audita con `eventos_procesados.recibido_en`.

### 14.3 Índices y restricciones

| Índice | Definición | Tipo | Justificación |
|---|---|---|---|
| `ux_contratos_catering_activo_por_paciente` | `UNIQUE (paciente_id) WHERE servicio_tipo = 'CATERING' AND estado IN ('ACTIVO', 'PENDIENTE_CONFIRMACION')` | **Respalda una invariante** | Respaldo físico de **C3 / RN-19**. Cubre la carrera entre dos contrataciones concurrentes que el handler no puede ver; una violación sale como 409 `C3_CATERING_YA_ACTIVO` (§13.4). Un catering pendiente también ocupa el lugar. Es viable porque C12 (proceso diario y red de seguridad al recontratar) garantiza que ningún contrato vencido conserve `estado = 'ACTIVO'` en el instante de recontratar |
| `ux_controles_evaluacion_id` | `UNIQUE (evaluacion_id)` | **Respalda una invariante** | Respaldo físico de **C10**: un control por evaluación, pase lo que pase con las entregas duplicadas de un bus *at-least-once* |
| `ux_servicios_catalogo_tipo_activo` | `UNIQUE (tipo) WHERE activo = true` | **Respalda una invariante** | Hace determinista `GetByTipoAsync`. Con dos servicios activos del mismo tipo, el precio contratado dependería del orden de inserción — un resultado que ninguna regla podría defender |
| `ix_contratos_paciente_id` | `(paciente_id)` | Acelera una consulta | `TieneCateringVigenteEnAsync` (C7) y `ExisteCateringActivoParaPacienteAsync` (C3) filtran por paciente en cada contratación y en cada evaluación recibida |
| `ix_contratos_fecha_contratacion` | `(fecha_contratacion)` | Acelera una consulta | `GetContratosQuery` (HU-23) acota por período en SQL |
| `ix_facturas_paciente_id` | `(paciente_id)` | Acelera una consulta | `GetFacturasByPacienteQuery` (HU-21) |
| `ix_facturas_referencia_id` | `(referencia_id)` | Acelera una consulta | Resolver la factura de un contrato o de un control sin recorrer la tabla |
| `ix_controles_adicionales_paciente_id` | `(paciente_id)` | Acelera una consulta | `GetControlesByPacienteQuery` (soporte de HU-22) |
| `IX_factura_lineas_factura_id` | `(factura_id)` | Acelera una consulta | Generado por la FK; sostiene el `Include(f => f.Lineas)` de `FacturaRepository.GetByIdAsync` |

**Los tres primeros no son optimizaciones: son la última línea de defensa.** Si se caen, una invariante se puede violar bajo concurrencia sin que el handler lo vea, porque la carrera solo ocurre entre dos transacciones concurrentes (§15.4). Los seis restantes solo afectan al tiempo de respuesta: quitarlos degrada, no corrompe.

**Ninguna FK entre agregados.** `contratos.factura_id`, `controles_adicionales.factura_id`, `facturas.referencia_id`, `contratos.paciente_id` y `controles_adicionales.evaluacion_id` son columnas `uuid` sin restricción referencial. La integridad la garantiza el commit único de C5, no la base.

### 14.4 Convenciones de persistencia aplicadas

| Convención | Cómo se aplica aquí | Línea concreta del mapeo |
|---|---|---|
| **Colecciones dentro de un agregado** | `Factura.Lineas` es la **única colección** del microservicio. Campo privado `_lineas`, propiedad pública `IReadOnlyCollection<LineaFactura>`, navegación por string e `Ignore` de la propiedad pública | `builder.HasMany(typeof(LineaFactura), "_lineas").WithOne().HasForeignKey("factura_id").OnDelete(DeleteBehavior.Cascade);` seguido de `builder.Ignore(f => f.Lineas);` en `FacturaConfig` |
| **VO de un solo valor** | Los siete IDs tipados y los cuatro enums persistidos (`TipoServicio`, `EstadoContrato`, `EstadoFactura`, `OrigenFactura`) | `builder.Property(c => c.PacienteId).HasConversion(id => id.Value, value => PacienteId.From(value));` y `builder.Property(c => c.Estado).HasConversion<string>().HasMaxLength(30);` |
| **VO de varios campos con `OwnsOne`** | `Money` (ocho instancias), `Servicio`, `Vigencia`, `Pago`. **`Money` siempre dos columnas, jamás una** | `builder.OwnsOne(f => f.Total, m => { m.Property(x => x.Monto).HasColumnName("total_monto").HasPrecision(18, 2); m.Property(x => x.Moneda).HasColumnName("total_moneda").HasMaxLength(3); });` |
| **VO opcionales** | `Contrato.Pago` es 0..1: sin configuración especial. Las cuatro columnas en `null` significan «sin instancia» | `builder.OwnsOne(c => c.Pago, pago => { … });` sin `IsRequired` |
| **Regla crítica de owned types y `Clonar()`** | El precio recorre tres dueños distintos (`ServicioCatalogo` → `Servicio` → `LineaFactura`) y **se clona en cada salto** | `ObtenerServicioParaContrato() => Servicio.Crear(Tipo, Nombre, PrecioVigente.Clonar());`, `servicio.Clonar()` en `Contrato.Contratar`/`ContratarCatering` y `detalle.PrecioUnitario.Clonar()` dentro de `Factura.Emitir` |
| **Estructuras profundamente anidadas** | **No aplica.** El anidamiento máximo es de dos niveles (`Servicio → Money`, `Pago → Money`) y no hay colecciones de VO dentro de entidades hijas. **Ninguna columna `jsonb` en este microservicio** | — |
| **`ValueGeneratedNever()` en toda PK `Guid`** | Toda PK `uuid`: las cinco tablas de agregados y entidad hija (**incluida `factura_lineas`**), `pacientes_conocidos` y `outbox_messages` | `builder.Ignore(f => f.Id); builder.Property(f => f.FacturaId).HasColumnName("id").HasConversion(id => id.Value, value => FacturaId.From(value)).ValueGeneratedNever();` y lo mismo con `LineaId` en `LineaFacturaConfig` |
| **Índice único filtrado para «máximo un X activo por paciente»** | `ux_contratos_catering_activo_por_paciente` respalda C3 / RN-19 | `builder.HasIndex(c => c.PacienteId, "ux_contratos_catering_activo_por_paciente").IsUnique().HasFilter("servicio_tipo = 'CATERING' AND estado IN ('ACTIVO', 'PENDIENTE_CONFIRMACION')");` |
| **IDs tipados en LINQ: comparar el tipo completo** | Todo handler y todo query handler convierte el `Guid` a su tipo **antes** de la expresión LINQ | `var pacienteId = PacienteId.From(request.PacienteId);` y después `.Where(f => f.PacienteId == pacienteId)`. **Nunca** `f.PacienteId.Value == request.PacienteId` |
| **Unidad de trabajo y eventos** | `UnitOfWork.CommitAsync` recorre el `ChangeTracker`, recoge los `DomainEvents`, los limpia, los publica por MediatR y **después** llama a `SaveChangesAsync` | `ContratosDbContext` ignora además el tipo `DomainEvent` para que no intente persistirlo |
| **Repositorios** | `IRepository<T>` solo aporta `GetByIdAsync` y `AddAsync`; todo lo que cruza agregados exige un método explícito (§14.5) | — |
| **Migraciones automáticas** | Bloque en `Program.cs` que se ejecuta en `Development` o con `Database:MigrarAlArrancar=true`, resolviendo el `DbContext` desde un scope antes del pipeline HTTP | `using var scope = app.Services.CreateScope(); scope.ServiceProvider.GetRequiredService<ContratosDbContext>().Database.Migrate();` |

### 14.5 Repositorios

`IRepository<T>` del núcleo solo define `GetByIdAsync` y `AddAsync`. Toda invariante que cruce agregados exige un método declarado explícitamente en la interfaz específica del microservicio. **Estas cuatro interfaces se declaran en `Contratos.Application`**, no en `Contratos.Domain`: son el puerto que necesitan las invariantes de orquestación de §6.1, y es Application quien las consume desde los handlers; Infrastructure las implementa sin invertir la flecha de dependencias:

| Método | Interfaz | Para qué |
|---|---|---|
| `GetByTipoAsync(tipo)` | `IServicioCatalogoRepository` | Resolver el servicio al contratar y al tasar un control (§5.7) |
| `ExisteCateringActivoParaPacienteAsync(pacienteId, fecha)` | `IContratoRepository` | C3 con solape de vigencia |
| `TieneCateringVigenteEnAsync(pacienteId, fecha)` | `IContratoRepository` | C7 — RN-06 |
| `GetActivosVencidosDePacienteYTipoAsync(pacienteId, tipo, hoy)` | `IContratoRepository` | C12 — red de seguridad al recontratar |
| `GetActivosVencidosAsync(hoy)` | `IContratoRepository` | C12 — proceso diario |
| `GetPendientesCreadosAntesDeAsync(limite)` | `IContratoRepository` | Saga — TIMEOUT (usa `fecha_creacion`) |
| `ExistePorEvaluacionAsync(evaluacionId)` | `IControlAdicionalRepository` | C10 |

`ExisteCateringActivoParaPacienteAsync` y `TieneCateringVigenteEnAsync` responden preguntas distintas y su consulta difiere: la primera es «¿hay un catering `ACTIVO` **o `PENDIENTE_CONFIRMACION`** cuya vigencia cubra la fecha de inicio del nuevo?» (C3) y la segunda «¿había un catering `ACTIVO` que cubriera ese día concreto?» (C7). Un catering pendiente ocupa el lugar de C3 pero no exime de cobrar un control, porque todavía no está contratado.

`FacturaRepository.GetByIdAsync` hace `Include(f => f.Lineas)`: una factura sin sus líneas no es una factura, y C11 no se puede verificar sobre ella.

### 14.6 Migraciones, concurrencia y unidad de trabajo

- **Migraciones** (`Infrastructure/Migrations/`): `InicialContratos` (esquema de los cinco agregados y la réplica), `MensajeriaOutboxInbox` (`outbox_messages`, `eventos_procesados`) `SagaCateringYFechasDeAuditoria` (estado `PENDIENTE_CONFIRMACION`/`ANULADO`, `factura_id` nulable, `fecha_creacion`/`fecha_modificacion`; las filas existentes toman `now()` del momento de migrar) `OutboxTopeDeIntentos` (`intentos`, `ultimo_error` y `fallido_en` en `outbox_messages`) y `AgregarCorrelationIdAlOutbox` (`correlation_id varchar(64)` nulable en `outbox_messages`, H3). Se generan con `dotnet ef migrations add` y se aplican al arrancar (§17.3). `ContratosDbContextFactory` permite generarlas en tiempo de diseño.
- **Concurrencia**: `Contrato` tiene un token de concurrencia sobre `xmin` (`IsRowVersion`) que resuelve la carrera entre una respuesta de la saga y el TIMEOUT; la colisión sale como 409 `CONFLICTO_DE_CONCURRENCIA` (§13.4).
- **Unidad de trabajo**: `UnitOfWork.CommitAsync` recoge los `DomainEvents` del `ChangeTracker`, los limpia, los publica por MediatR (las políticas escriben en el outbox, §8.2) y **después** llama a `SaveChangesAsync`: agregados y outbox entran en una sola transacción. `ContratosDbContext` ignora el tipo `DomainEvent`. Cada handler hace a lo sumo un `CommitAsync`.


---

## 15. Plan de pruebas

Tres capas con xUnit: Domain y Application sin base de datos (repositorios *fake* en memoria) e Integración contra PostgreSQL real con Testcontainers (§15.4, §21.6). Cada test es trazable a una invariante `Cn` y a su `RN-xx`. Las aserciones usan `Assert` de xUnit (K).

### 15.1 Domain — obligatorio

**Una fila por invariante de dominio.** Una invariante sin test es visible por ausencia.

| Invariante | Clase de test | Nombre del test | Qué afirma |
|---|---|---|---|
| **C6** | `Facturas/FacturaTests` | `MarcarPagada_SobreEmitida_PasaAPagada` | La transición legal ocurre |
| **C6** | `Facturas/FacturaTests` | `MarcarPagada_SobrePagada_FallaConEstadoFacturaInvalido` | `PAGADA` es terminal |
| **C6** | `Facturas/FacturaTests` | `Anular_SobreEmitida_PasaAAnulada` | La segunda transición legal ocurre |
| **C6** | `Facturas/FacturaTests` | `Anular_SobrePagada_FallaConEstadoFacturaInvalido` | **Una factura cobrada nunca se anula** — sostiene C8 |
| **C6** | `Facturas/FacturaTests` | `Anular_SobreAnulada_Falla` | `ANULADA` es terminal |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConDosLineas_CalculaSubtotalEsperado` | `Subtotal = Σ líneas` |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConPorcentaje13_CalculaImpuestoYTotalEsperados` | El valor por defecto de RN-25 produce el total esperado |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConPorcentajeCero_ImpuestoEsCeroYTotalIgualASubtotal` | Borde inferior del rango |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConPorcentaje21_AjustaElCalculo` | La tasa es **configurable**, no 13 fijo |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConPorcentajeFueraDeRango_FallaConPorcentajeImpuestoInvalido` | `0 ≤ pct ≤ 100` |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_SinLineas_FallaConFacturaSinLineas` | No hay factura vacía |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConLineasDeMonedasDistintas_FallaConMonedasIncompatibles` | C18 se propaga al sumar |
| **C11** | `Facturas/FacturaCalculoTests` | `Emitir_ConMontoQueRequiereRedondeo_SubtotalMasImpuestoIgualaTotalExactamente` | **La factura cuadra al céntimo** |
| **C12** | `Contratos/ContratoTests` | `Completar_ConVigenciaVencida_PasaACompletado` | El cierre perezoso funciona |
| **C12** | `Contratos/ContratoTests` | `Completar_ConVigenciaEnCurso_FallaConNoCompletable` | No se cierra un contrato vivo |
| **C12** | `Contratos/ContratoTests` | `Completar_SobreContratoCancelado_FallaConNoCompletable` | `CANCELADO` no se recicla |
| **C13** | `Contratos/ContratoTests` | `RegistrarPago_DosVeces_FallaConPagoYaRegistrado` | El pago es único |
| **C14** | `Contratos/ContratoTests` | `RegistrarPago_SobreContratoCancelado_FallaConEstadoInvalido` | `CANCELADO` no admite pago |
| **C14** | `Contratos/ContratoTests` | `Cancelar_ContratoYaCancelado_FallaConNoCancelable` | `CANCELADO` es terminal |
| **§5.7** | `Contratos/ContratoTests` | `EstadoDerivado_DentroDeVigencia_DevuelveActivo` | El derivado es correcto en el caso normal |
| **§5.7** | `Contratos/ContratoTests` | `EstadoDerivado_ElDiaExactoDeFechaFin_DevuelveActivo` | **El borde superior está incluido** |
| **§5.7** | `Contratos/ContratoTests` | `EstadoDerivado_ElDiaSiguienteAFechaFin_DevuelveCompletado` | El día siguiente ya no |
| **§5.7** | `Contratos/ContratoTests` | `EstadoDerivado_SobreContratoCancelado_DevuelveCanceladoAunqueVigenciaHayaPasado` | `CANCELADO` gana sobre el tiempo |
| **§5.6** | `Contratos/ContratoTests` | `EsCatering_DistingueCorrectamente` | Teoría sobre los tres `TipoServicio` |
| **C15** | `Catalogo/ServicioCatalogoTests` | `Crear_SinNombre_FallaConNombreRequerido` | El nombre es obligatorio |
| **C15** | `Catalogo/ServicioCatalogoTests` | `ActualizarPrecio_SobreServicioInactivo_FallaConInactivo` | No se tarifa lo que no se vende |
| **C15** | `Catalogo/ServicioCatalogoTests` | `ObtenerServicioParaContrato_TrasActualizarPrecio_ConservaElPrecioCopiado` | **RN-26: el contrato no cambia** |
| **C15** | `Catalogo/ServicioCatalogoTests` | `ObtenerServicioParaContrato_DevuelveUnMoneyClonado_NoLaMismaInstancia` | La copia es real, no la misma referencia |
| **C15** | `Catalogo/ServicioCatalogoTests` | `Desactivar_LlamadoDosVeces_EsIdempotente` | El `DELETE` es idempotente |
| **C15** | `Shared/ServicioTests` | `Constructor_SinNombre_Falla` | El VO también lo exige |
| **C17** | `Shared/VigenciaTests` | `Constructor_ConFechaFinAnteriorAInicio_Falla` | Rango invertido rechazado |
| **C17** | `Shared/VigenciaTests` | `Constructor_ConDuracionIncoherenteConFechas_Falla` | Los tres campos deben cuadrar |
| **C17** | `Shared/VigenciaTests` | `Desde_Con15Dias_ProduceFechaFinInicioMas14Dias` | **El `−1` de RN-01b** |
| **C17** | `Shared/VigenciaTests` | `EstaVigenteEn_EsVerdaderoEnAmbosBordesYFalsoUnDiaDespues` | Bordes incluidos |
| **C18** | `Shared/MoneyTests` | `Crear_ConMonedaValida_ConstruyeElVO` | Teoría sobre `BOB` y `USD` |
| **C18** | `Shared/MoneyTests` | `Crear_ConMonedaFueraDeLaListaCerrada_FallaConMonedaInvalida` | **`EUR` se rechaza en el propio VO** (C18) |
| **C18** | `Shared/MoneyTests` | `Constructor_ConMontoNegativo_Falla` | Monto ≥ 0 |
| **C18** | `Shared/MoneyTests` | `Sumar_ConMonedasDistintas_Falla` | No se mezclan monedas |
| **C18** | `Shared/MoneyTests` | `PorPorcentaje_Redondea2Decimales` | Redondeo `AwayFromZero` |
| **C18** | `Shared/MoneyTests` | `Clonar_DevuelveOtraInstanciaConElMismoValor` | La copia profunda de los owned types (§14.4) |
| **C19** | `Shared/LineaFacturaTests` | `Subtotal_SeCalculaYNoSeRecibe` | `Cantidad × PrecioUnitario` |
| **C19** | `Shared/LineaFacturaTests` | `Constructor_ConCantidadCero_Falla` | Cantidad > 0 |
| **C19** | `Shared/LineaFacturaTests` | `Constructor_SinConcepto_Falla` | Concepto obligatorio |
| **C20** | `Shared/PagoTests` | `Constructor_ConMontoInvalido_Falla` | Monto > 0 |
| **C20** | `Shared/PagoTests` | `Constructor_ConReferenciaNula_LaNormalizaAVacio` | Nunca `null` |
| **C21** | `Controles/ControlAdicionalTests` | `Generar_ConCobroPositivo_NaceSinPagar` | Nace en `Pagado = false` |
| **C21** | `Controles/ControlAdicionalTests` | `Generar_ConCobroCero_FallaConCobroInvalido` | Cobro > 0 |
| **C21** | `Controles/ControlAdicionalTests` | `MarcarPagado_SobreControlNoPagado_QuedaPagado` | La transición legal |
| **C21** | `Controles/ControlAdicionalTests` | `MarcarPagado_SobreControlYaPagado_FallaConYaPagado` | Se paga una sola vez |
| **C22** | `Shared/TypedIdsTests` | `ContratoId_From_ConGuidVacio_Falla` y sus seis hermanos | Ningún ID admite `Guid.Empty` |
| **C22** | `Shared/TypedIdsTests` | `New_ProduceUnIdNoVacio` | La factoría genera ids válidos |
| **C4** | `Contratos/ContratoSagaTests` | `ContratarCatering_ConDuracionDistintaDe15o30_FallaConC4` | La regla 15/30 la comprueba el agregado |
| **C23** | `Contratos/ContratoSagaTests` | `ContratarCatering_ConDuracionValida_NacePendienteSinFactura` · `Contratar_ConServicioCatering_FallaConC23PorqueRequiereConfirmacion` · `ContratarCatering_ConServicioQueNoEsCatering_FallaConC23` | El catering nace pendiente y sin factura, y solo por `ContratarCatering` |
| **C23** | `Contratos/ContratoSagaTests` | `Confirmar_ContratoPendiente_PasaAActivoConFacturaYEmiteContratoConfirmado` · `Confirmar_ContratoYaActivo_FallaConC23NoConfirmable` · `Anular_ContratoPendiente_PasaAAnuladoYEmiteContratoAnulado` · `Anular_ContratoActivo_FallaConC23NoAnulable` | Confirmar o anular una sola vez y solo desde `PENDIENTE_CONFIRMACION` |

Las invariantes **C1, C2, C3, C5, C7, C8, C9, C10, C13 (monto exacto) y C16 no aparecen aquí**: son de orquestación (§6.1) y su test vive en §15.2. Es la consecuencia directa de que el agregado no las garantice.

### 15.2 Application — liviano

Casos que aplican aquí: validaciones que cruzan agregados o repositorios, idempotencia de los manejadores de integración, la saga de catering y políticas que reaccionan a eventos de dominio. Repositorios *fake* en memoria: `FakeContratoRepository`, `FakeFacturaRepository`, `FakeControlAdicionalRepository`, `FakeServicioCatalogoRepository`, `FakePacienteConocidoStore`, `FakeIntegrationEventPublisher`, `FakeUnitOfWork`.

| Caso | Clase de test | Tests |
|---|---|---|
| **Validaciones que cruzan agregados o repositorio** | `ContratarServicioCommandHandlerTests` | `Handle_PacienteDesconocido_FallaConC1` · `Handle_CateringSinPlanActivo_FallaConC2` · `Handle_SegundoCateringActivo_FallaConC3` · `Handle_SegundoCateringConVigenciaQueSolapaEnFechaDistinta_FallaConC3` · `Handle_CateringConDuracionDePlanFueraDe15O30_FallaConC4` · `Handle_ServicioInactivo_FallaConC9` · `Handle_ServicioAusenteDelCatalogo_FallaConCatalogoMalConfiguradoYEsFailure` |
| **«Máximo 1 activo por paciente» y cierre perezoso** | `ContratarServicioCommandHandlerTests` | `Handle_CateringAnteriorVencido_LoCompletaAntesDeContratarElNuevo` (C12 + C3) |
| **RN-01b y RN-26 en el handler** | `ContratarServicioCommandHandlerTests` | `Handle_Catering_CopiaLaVigenciaDelPlanYNoDelCommand` · `Handle_Catering_IgnoraLaFechaInicioEnviadaPorElCliente` · `Handle_UnCambioDePrecioPosterior_NoAlteraElContratoYaEmitido` |
| **C5 y RN-25 en el handler** | `ContratarServicioCommandHandlerTests` | `Handle_HappyPath_EmiteFacturaYContratoEnElMismoCommit` · `Handle_ElTotalUsaElPorcentajeConfiguradoEnFacturacionOptions_NoUnTrecePorCientoFijo` |
| **C13, monto exacto** | `RegistrarPagoCommandHandlerTests` | `Handle_HappyPath_MarcaFacturaPagadaYRegistraElPagoEnElContrato` · `Handle_MontoDistintoDelTotal_FallaConC13` · `Handle_MonedaDistintaDeLaDeLaFactura_FallaConC13` · `Handle_ContratoInexistente_FallaConContratoNoEncontrado` |
| **C8, rama condicional entre dos agregados** | `CancelarContratoCommandHandlerTests` | `Handle_FacturaEmitida_SeAnulaAlCancelar` · `Handle_FacturaYaPagada_C8_PermanecePagadaAlCancelar` · `Handle_ContratoInexistente_FallaConContratoNoEncontrado` |
| **C21 y C6 combinados** | `RegistrarPagoControlCommandHandlerTests` | `Handle_HappyPath_MarcaControlYFacturaComoPagados` · `Handle_ControlInexistente_FallaConControlNoEncontrado` |
| **Idempotencia de los manejadores de integración (C7, C10)** | `ProcesarEvaluacionRegistradaCommandHandlerTests` | `Handle_ControlSinCatering_GeneraControlYFactura` · `Handle_ControlConCateringVigente_NoGeneraNada` · `Handle_Quincenal_NoGeneraNadaAunqueNoHayaCatering` · `Handle_Inicial_NoGeneraNadaAunqueNoHayaCatering` · `Handle_MismaEvaluacionDosVeces_C10_GeneraUnSoloControl` · `Handle_MismaEvaluacionDosVeces_LaSegundaVezNiSiquieraConsultaLaVigenciaDelCatering` |
| **Idempotencia del read model** | `PacienteConocidoIntegracionTests` | `ProcesarPacienteRegistrado_LuegoProcesarPlanAsignado_ConservaAmbosGruposDeCampos` · `ProcesarPlanAsignado_ConPacienteAunNoRegistrado_CreaLaReplicaConIdentidadVacia` · `ReprocesarPacienteRegistrado_NoDuplicaLaReplica` · `ReprocesarPlanAsignado_NoDuplicaLaReplica` |
| **Políticas que reaccionan a eventos de dominio** | `PublicarServicioContratadoHandlerTests` | `Handle_TomaNombreYNroIdentificacionDeLaReplica` (C16) · `Handle_Catering_ConservaLaDuracionEnElEventoDeIntegracion` · `Handle_Evaluacion_AnulaLaDuracionAunqueElDominioTraigaUnDia` · `Handle_Evaluacion_LaFechaDeInicioNuncaEsNula` · `Handle_PacienteSinReplica_FallaConPacienteSinReplica` |
| **Políticas, traducción de importes** | `PublicarFacturaEmitidaHandlerTests` | `Handle_MapeaMontoYMonedaDesdeElTotal` — verifica que se publica el **Total**, no el subtotal |
| **Configuración de RN-25** | `FacturacionOptionsTests` | `Los_valores_por_defecto_son_los_de_RN_25` — 13 % y `BOB` |
| **Catálogo (HU-20)** | `Catalogo/*HandlerTests` | `Handle_HappyPath_CreaYPersisteElServicio` · `Handle_HappyPath_ActualizaElPrecioVigente` · `Handle_HappyPath_DesactivaElServicio` · `Handle_ServicioInexistente_FallaConServicioNoEncontrado` en los dos handlers que buscan por id |
| **Saga de catering** | `Saga/ConfirmarContratoCateringCommandHandlerTests`, `Saga/AnularContratoCateringCommandHandlerTests`, `Saga/AnularContratosSinRespuestaCommandHandlerTests` | `Handle_ContratoPendiente_LoActivaYEmiteLaFacturaConElPrecioCongelado` · `Handle_ContratoAnuladoPorTimeout_NoLoReviveNiFactura` · `Handle_ContratoPendiente_LoAnulaConElMotivoRecibido` · `Handle_PendienteCreadoHaceMasDelPlazo_LoAnulaPorTimeout` · `Handle_PendienteDentroDelPlazo_NoLoToca` · `Handle_PlazoConfigurable_UsaElValorDeSagaOptions` |
| **Proceso diario** | `Tareas/CompletarContratosVencidosCommandHandlerTests` | `Handle_ContratoCuyaVigenciaTerminoAyer_LoCompletaYEmiteContratoCompletado` · `Handle_ContratoQueTerminaHoy_SigueActivo` · `Handle_PendienteVencido_NoSeCompleta` |
| **Reloj de negocio (D7)** | `Configuration/ZonaNegocioTests` | «Hoy» en `America/La_Paz` con un reloj fijo |

**Los tres tests que más protegen.**

1. `Emitir_ConMontoQueRequiereRedondeo_SubtotalMasImpuestoIgualaTotalExactamente` — verifica que la factura **cuadra**, no solo que se creó. Un descuadre de céntimos se descubre cuando ya se cobró.
2. `Handle_Catering_CopiaLaVigenciaDelPlanYNoDelCommand` — protege RN-01b y, con ella, la coherencia entre BC2, BC3 y BC4. Si el cliente pudiera elegir fechas, se vendería catering sin recetas.
3. `Handle_MismaEvaluacionDosVeces_C10_GeneraUnSoloControl` — es la garantía de que un bus *at-least-once* no cobrará dos veces al paciente.

### 15.3 Contratos de eventos

Un test liviano de serialización por evento publicado o consumido (K4): instanciar el DTO, serializar o deserializar, y comparar contra el contrato del catálogo de eventos (§5), **incluidos los campos opcionales**. No se usa Pact (DV-3, §19).

| Evento | Dirección | Test | Qué verifica |
|---|---|---|---|
| `paciente.registrado` | Consumido | `PacienteRegistradoJsonTests.Deserializa_el_contacto_anidado` | Los cuatro campos, con `contacto` como objeto anidado y no aplanado |
| `evaluacion.registrada` | Consumido | `EvaluacionRegistradaJsonTests.Deserializa_los_cuatro_campos_con_tipo_como_string` | `tipo` llega como string en mayúsculas, nunca como ordinal |
| Contrato histórico del plan (`PlanAlimenticioAsignadoIntegrationEvent`) | Ya no se consume (DV-1) | `PlanAlimenticioAsignadoJsonTests.Deserializa_el_detalle_completo_de_tres_niveles` | `planId`, `pacienteId`, `fechaInicio`, `duracionDias` y los tres niveles `DiaDetalle → TiempoDetalle → RecetaDetalle` del record histórico |
| `servicio.contratado` | Publicado | `ServicioContratadoJsonTests.Serializa_los_siete_campos_con_duracionDias_nulo_fuera_de_catering` · `Serializa_duracionDias_solo_con_catering` | `duracionDias` nulo salvo `CATERING`; `fechaInicio` **nunca** nulo |
| `plan_nutricional.creado` | Consumido | `PlanNutricionalCreadoJsonTests.Deserializa_el_payload_completo_de_plan_nutricional_en_snake_case` | El payload completo en snake_case de ms-plan-nutricional se lee con `SnakeCaseLower`; `plan_id`, `paciente_id`, `fecha_inicio` y `duracion_dias` llegan, y los campos que BC3 no usa se toleran |
| `factura.emitida` | Publicado | `FacturaEmitidaJsonTests.Serializa_monto_y_moneda_por_separado_desde_el_Total` | Siete campos planos; `monto` es el **Total** |
| `contrato.cancelado` | Publicado | `ContratoCanceladoJsonTests.Serializa_los_seis_campos_del_catalogo` · `Serializa_motivo_presente_con_valor_null_cuando_no_hay_motivo` | Los seis campos del catálogo; `motivo` presente aunque valga `null` |
| `contrato.completado` | Publicado | `ContratoCompletadoJsonTests.Serializa_los_cuatro_campos_del_catalogo` | Los cuatro campos del catálogo |
| `calendario.creado`, `calendario.rechazado` | Consumidos | `ManejadoresCalendarioTests` | `contrato_id` presente → comando; nulo o ausente → sin efecto; vacío → incumple el contrato; rechazo → anulación con el motivo recibido |
| `contrato.confirmado`, `contrato.anulado` | Publicados | `PublicarEventosDeSagaTests` | Los cinco y seis campos del catálogo |

Es la defensa automática contra que un contrato se rompa de un lado sin que el otro se entere. No requiere PostgreSQL ni bus real.

### 15.4 Cobertura, ejecución y lo que no se prueba

| Capa | Proyecto | Qué contiene | Cómo se ejecuta |
|---|---|---|---|
| Domain | `Contratos.Domain.Tests` | §15.1 | `dotnet test tests/Contratos.Domain.Tests` |
| Application | `Contratos.Application.Tests` | §15.2 y §15.3 | `dotnet test tests/Contratos.Application.Tests` |
| Integración | `Contratos.IntegrationTests` | Flujos F4 a F12 (§21.6); `MiddlewareDeErroresTests` y `ContextoDeCorrelacionTests` llevan `Capa=Unit` porque no usan la base | `dotnet test --filter Capa=Integracion` (requiere Docker) |

El rasgo `Capa=Unit` solo lo llevan algunas clases (`ContratoSagaTests`, las de `Saga/` y `Tareas/` de Application, `ZonaNegocioTests`, `MiddlewareDeErroresTests` y `ContextoDeCorrelacionTests`): `dotnet test --filter Capa=Unit` **no** ejecuta todo Domain y Application, que se corren por proyecto como indica la tabla. Regla de cobertura (K4): un test por invariante, un test de contrato por evento y el Outbox y el Inbox con al menos un test de integración (F4 el Inbox; F10 la escritura del Outbox, que lee la tabla `outbox_messages` con el publicador real, y F11 el relay).

| Qué no se prueba | Riesgo aceptado |
|---|---|
| **Concurrencia real sobre C3** | Dos contrataciones simultáneas de catering para el mismo paciente. El índice único filtrado es la defensa; ningún test lanza dos transacciones a la vez |
| **Broker y Consul reales** | Los flujos de integración no levantan RabbitMQ ni Consul (§21.6). La prueba de punta a punta del sistema es `pruebas/flujo-e2e.ps1` del repositorio del API Gateway |
| **El relay del outbox contra un RabbitMQ real** | Se prueban la escritura del outbox (F10), el ciclo del relay con un publicador falso (F11) y el inbox (F4), no la publicación con *publisher confirms*: el proyecto de integración no levanta un broker |
| **`correlation_id` en el mensaje AMQP real** (H3) | F11 prueba que el relay entrega a `IPublicadorOutbox` el id de la fila; que `RabbitMqPublicador` lo ponga en `properties.CorrelationId` y que `ConsumidorEventosIntegracion` lo lea de `BasicProperties` no se prueba sin broker (lo cubre `flujo-e2e.ps1` del gateway). Tampoco se prueba el formato de los logs (`IncludeScopes`) |

---

## 16. Trazabilidad

La cadena completa, del enunciado del cliente a la línea de test. Es lo que permite responder «¿dónde está implementada esta regla?» en un segundo.

| RN | Invariante | Método del dominio o handler | Archivo de código | Test |
|---|---|---|---|---|
| RN-01 | C9, C15 | `ServicioCatalogo.Crear`, `.Desactivar` | `Domain/Catalogo/ServicioCatalogo.cs` | `ServicioCatalogoTests.Crear_SinNombre_FallaConNombreRequerido` |
| RN-01 | C17 | `Vigencia.Desde` | `Domain/Shared/Vigencia.cs` | `VigenciaTests.Desde_Con15Dias_ProduceFechaFinInicioMas14Dias` |
| **RN-01b** | **C4** | `ContratarServicioCommandHandler` (bloque `CATERING`) + `Vigencia.Desde` | `Application/Contratos/ContratarServicio/ContratarServicioCommandHandler.cs` | `ContratarServicioCommandHandlerTests.Handle_Catering_CopiaLaVigenciaDelPlanYNoDelCommand` |
| **RN-01b** | **C4** | Réplica del plan | `Application/ReadModels/PacienteConocido.cs` | `PacienteConocidoIntegracionTests.ReprocesarPlanAsignado_NoDuplicaLaReplica` |
| RN-03 | C2 | `ContratarServicioCommandHandler` (`TienePlanActivo`) | `Application/Contratos/ContratarServicio/ContratarServicioCommandHandler.cs` | `ContratarServicioCommandHandlerTests.Handle_CateringSinPlanActivo_FallaConC2` |
| RN-05 | C1 | `ContratarServicioCommandHandler` (lectura de la réplica) | idem | `ContratarServicioCommandHandlerTests.Handle_PacienteDesconocido_FallaConC1` |
| **RN-05** | **C5** | `Factura.Emitir` + `Contrato.Contratar` + `UnitOfWork.CommitAsync` | `Domain/Facturas/Factura.cs`, `Domain/Contratos/Contrato.cs`, `Infrastructure/Persistence/UnitOfWork.cs` | `ContratarServicioCommandHandlerTests.Handle_HappyPath_EmiteFacturaYContratoEnElMismoCommit` |
| **RN-06** | **C7** | `ProcesarEvaluacionRegistradaCommandHandler` + `IContratoRepository.TieneCateringVigenteEnAsync` | `Application/Integracion/ProcesarEvaluacionRegistrada/…Handler.cs`, `Infrastructure/Persistence/Repositories/ContratoRepository.cs` | `ProcesarEvaluacionRegistradaCommandHandlerTests.Handle_ControlConCateringVigente_NoGeneraNada` |
| RN-06 | C21 | `ControlAdicional.Generar`, `.MarcarPagado` | `Domain/Controles/ControlAdicional.cs` | `ControlAdicionalTests.MarcarPagado_SobreControlYaPagado_FallaConYaPagado` |
| RN-18 | C6 | `Factura.MarcarPagada`, `.Anular` | `Domain/Facturas/Factura.cs` | `FacturaTests.Anular_SobrePagada_FallaConEstadoFacturaInvalido` |
| RN-18 | C8 | `CancelarContratoCommandHandler` (rama por estado) | `Application/Contratos/CancelarContrato/CancelarContratoCommandHandler.cs` | `CancelarContratoCommandHandlerTests.Handle_FacturaYaPagada_C8_PermanecePagadaAlCancelar` |
| RN-18 | C13 | `Contrato.RegistrarPago` + `RegistrarPagoCommandHandler` | `Domain/Contratos/Contrato.cs`, `Application/Contratos/RegistrarPago/…Handler.cs` | `ContratoTests.RegistrarPago_DosVeces_FallaConPagoYaRegistrado`, `RegistrarPagoCommandHandlerTests.Handle_MontoDistintoDelTotal_FallaConC13` |
| RN-18 | C20 | `Pago` (constructor) | `Domain/Shared/Pago.cs` | `PagoTests.Constructor_ConMontoInvalido_Falla` |
| **RN-19** | **C3** | `ContratarServicioCommandHandler` + índice `ux_contratos_catering_activo_por_paciente` | `Application/Contratos/ContratarServicio/…Handler.cs`, `Infrastructure/Persistence/Configurations/ContratoConfig.cs` | `ContratarServicioCommandHandlerTests.Handle_SegundoCateringActivo_FallaConC3` |
| RN-20 | C12 | `Contrato.Completar` | `Domain/Contratos/Contrato.cs` | `ContratoTests.Completar_ConVigenciaEnCurso_FallaConNoCompletable` |
| RN-20 | C14 | `Contrato.Cancelar` | `Domain/Contratos/Contrato.cs` | `ContratoTests.Cancelar_ContratoYaCancelado_FallaConNoCancelable` |
| **RN-25** | **C11** | `Factura.Emitir` (cálculo completo) | `Domain/Facturas/Factura.cs` | `FacturaCalculoTests.Emitir_ConMontoQueRequiereRedondeo_SubtotalMasImpuestoIgualaTotalExactamente` |
| RN-25 | C11 | `FacturacionOptions.PorcentajeImpuesto` | `Application/Configuration/FacturacionOptions.cs` | `FacturacionOptionsTests.Los_valores_por_defecto_son_los_de_RN_25` |
| RN-25 | C18 | `Money` (constructor, `Sumar`, `PorPorcentaje`) | `Domain/Shared/Money.cs` | `MoneyTests.Crear_ConMonedaFueraDeLaListaCerrada_FallaConMonedaInvalida` |
| RN-25 | C19 | `LineaFactura.Subtotal` | `Domain/Shared/LineaFactura.cs` | `LineaFacturaTests.Subtotal_SeCalculaYNoSeRecibe` |
| **RN-26** | **C15** | `ServicioCatalogo.ObtenerServicioParaContrato` con `Money.Clonar` | `Domain/Catalogo/ServicioCatalogo.cs`, `Domain/Shared/Money.cs` | `ServicioCatalogoTests.ObtenerServicioParaContrato_TrasActualizarPrecio_ConservaElPrecioCopiado`, `ContratarServicioCommandHandlerTests.Handle_UnCambioDePrecioPosterior_NoAlteraElContratoYaEmitido` |
| RN-12 (participa) | C16 | `PublicarServicioContratadoHandler` | `Application/EventHandlers/PublicarServicioContratadoHandler.cs` | `PublicarServicioContratadoHandlerTests.Handle_TomaNombreYNroIdentificacionDeLaReplica` |
| Catálogo (`evaluacion.registrada`) | C10 | `ProcesarEvaluacionRegistradaCommandHandler` + índice `ux_controles_evaluacion_id` | `Application/Integracion/ProcesarEvaluacionRegistrada/…Handler.cs`, `Infrastructure/Persistence/Configurations/ControlAdicionalConfig.cs` | `ProcesarEvaluacionRegistradaCommandHandlerTests.Handle_MismaEvaluacionDosVeces_C10_GeneraUnSoloControl` |
| — | C22 | `TypedIdValidator.ValidarNoVacio` | `Domain/Shared/TypedIdValidator.cs` | `TypedIdsTests.ContratoId_From_ConGuidVacio_Falla` |
| RN-01b, RN-01 | C4 | `Contrato.ContratarCatering` (regla 15/30) | `Domain/Contratos/Contrato.cs` | `ContratoSagaTests.ContratarCatering_ConDuracionDistintaDe15o30_FallaConC4` |
| RN-05, RN-19 | C23 | `Contrato.ContratarCatering`, `Confirmar`, `Anular` + `ConfirmarContratoCateringCommandHandler` | `Domain/Contratos/Contrato.cs`, `Application/Saga/ConfirmarContratoCatering/…Handler.cs` | `ContratoSagaTests.Confirmar_ContratoPendiente_PasaAActivoConFacturaYEmiteContratoConfirmado`, `ConfirmarContratoCateringCommandHandlerTests.Handle_ContratoPendiente_LoActivaYEmiteLaFacturaConElPrecioCongelado`, F5-SagaCatering |
| RN-20 | C12 (proceso diario) | `CompletarContratosVencidosCommandHandler` + `TareasProgramadasBackgroundService` | `Application/Contratos/CompletarContratosVencidos/…Handler.cs`, `Infrastructure/Tareas/TareasProgramadasBackgroundService.cs` | `CompletarContratosVencidosCommandHandlerTests.Handle_ContratoCuyaVigenciaTerminoAyer_LoCompletaYEmiteContratoCompletado` |
| — | M4, M5 (Outbox, Inbox) | `OutboxIntegrationEventPublisher`, `ProcesadorMensajeIntegracion` | `Infrastructure/Messaging/` | F4-InboxAtomico (`InboxAtomicoTests`) |
| — | H3 (correlation id) | `ContextoDeCorrelacion`, `CorrelacionMiddleware`, `OutboxIntegrationEventPublisher`, `ProcesadorOutbox`, `ProcesadorMensajeIntegracion`, `TareasProgramadasBackgroundService` | `Infrastructure/Correlacion/`, `WebApi/Middleware/CorrelacionMiddleware.cs` | F12-Correlacion (`ContextoDeCorrelacionTests`, `CorrelacionHttpTests`, `CorrelacionOutboxTests`), F11 (`OutboxRelayTests.FilaConCorrelationId_*`, `FilaSinCorrelationId_*`) |
| — | S4 (pertenencia) | `Pertenencia` | `WebApi/Seguridad/Pertenencia.cs` | F8-Pertenencia (`PertenenciaTests`) |
| — | D7, D8 (reloj y auditoría) | `ZonaNegocio`, `Auditoria` | `Application/Configuration/ZonaNegocio.cs`, `Infrastructure/Persistence/Auditoria.cs` | `ZonaNegocioTests`, F7-Auditoria (`AuditoriaTests`) |

---

## 17. Guía de ejecución

### 17.1 Requisitos

- SDK de .NET 10 (`net10.0`, C# 13).
- Docker: PostgreSQL 16 para ejecutar localmente y para los tests de integración (Testcontainers).
- RabbitMQ y Consul solo hacen falta para ejecutar el servicio completo; los tests de integración no los usan (§21.6).

### 17.2 Configuración

Las claves se leen de `appsettings.json` / `appsettings.Development.json` y se sobrescriben con variables de entorno (el separador `:` pasa a `__`, por ejemplo `Jwt__Secret`).

| Clave | Valor por defecto | Uso |
|---|---|---|
| `ConnectionStrings:ContratosDatabase` | `Host=localhost;Port=5432;Database=contratos_db;Username=postgres;Password=postgres` (solo `appsettings.Development.json`) | Base del servicio. Sin esta clave el servicio no arranca fuera de `Development` |
| `Database:MigrarAlArrancar` | `false` (en `Development` siempre se migra) | Aplica las migraciones al arrancar (§14) |
| `Jwt:Secret`, `Jwt:Issuer`, `Jwt:Audience` | Secreto: ninguno en `appsettings.json` (uno de desarrollo en `appsettings.Development.json`); `nurtricenter-gateway`, `nurtricenter-api` | S6: los mismos valores en todos los servicios; en el contenedor salen de `JWT_SECRET` (obligatorio, R-8), `JWT_ISSUER` y `JWT_AUDIENCE`. Sin `Jwt:Secret` el servicio no arranca (`SecretoJwtTests`) |
| `RabbitMq:HostName`, `Port`, `UserName`, `Password`, `Exchange`, `Cola` | `localhost`, `5672`, `guest`, `guest` (solo un broker local de desarrollo; el compose exige `RABBITMQ_USER`/`RABBITMQ_PASSWORD` del `.env`), `nurtricenter.events`, `ms-contratos.eventos` | Broker (§21.1) |
| `ServiceDiscovery:ServiceDiscoveryAddress`, `Host`, `Port`, `ServiceId` | `http://localhost:8500`, `localhost`, `5030`, `ms-contratos` | Registro en Consul (H1) |
| `ServiceDiscovery:ReRegistroSegundos` | `10` | Cada cuánto `ServiceRegistration` comprueba su registro y lo rehace si Consul lo perdió (R-1, `MantenedorDeRegistro`) |
| `Facturacion:PorcentajeImpuesto` | `13` | Tasa de RN-25 (C11) |
| `Saga:TimeoutMinutos` | `10` | TIMEOUT de la saga de catering |
| `Tareas:Habilitado`, `Tareas:IntervaloSegundos` | `true`, `60` | Proceso programado (§21.5) |
| `Logging:Console:FormatterName` | `simple` | Sin él, .NET no aplica `FormatterOptions` y los scopes no se imprimen |
| `Logging:Console:FormatterOptions:IncludeScopes` | `true` | H3: cada línea de log de una petición, un mensaje o una ejecución del job lleva su `CorrelationId` (§21.7) |

### 17.3 Ejecución

| Qué | Comando (desde `elvis/ms-contratos-facturacion-modulo2`) |
|---|---|
| Compilar | `dotnet build` |
| Ejecutar localmente | `dotnet run --project src/Contratos.WebApi` → `http://localhost:5030/swagger` (necesita PostgreSQL en `localhost:5432`; sin RabbitMQ `/health` responde 503) |
| Contenedor propio | `docker compose up -d --build`: PostgreSQL (puerto host 5435) y la API (puerto host 5030, `ASPNETCORE_ENVIRONMENT=Production`, migraciones al arrancar). Requiere antes la infraestructura común (Consul, RabbitMQ y gateway, red `nurtricenter_net`), que levanta el `docker-compose.yml` del repositorio del API Gateway |
| Sistema completo | `ms-api-gateway/docker-compose.sistema.yml` |
| Migración nueva | `dotnet ef migrations add <Nombre> --project src/Contratos.Infrastructure --startup-project src/Contratos.WebApi` |
| Demostración | Colección Postman `NUR-TRICENTER-Defensa` y `pruebas/flujo-e2e.ps1`, ambas en el repositorio del API Gateway |

La solución es `Contratos.slnx` (4 proyectos en `src/` y 3 en `tests/`). Las pruebas se ejecutan según §15.

---

## 18. Decisiones de diseño

Solo decisiones reales, cada una con la alternativa que se descartó y su coste. Una decisión sin alternativa descartada no es una decisión: es una descripción.

| Decisión | Alternativa descartada | Motivo y coste de la alternativa |
|---|---|---|
| **`Factura` es un agregado propio** | Entidad hija dentro de `Contrato` | Nace de dos orígenes (`CONTRATACION` y `CONTROL_ADICIONAL`) y el segundo **no tiene contrato** (RN-06). Dentro del contrato sería imposible facturar un control. Coste de la alternativa: un `ControlAdicional` sin forma de emitir factura, o un `Contrato` ficticio de importe cero para colgarla. |
| **`ControlAdicional` es un agregado propio** | Entidad hija dentro de `Contrato` | Existe precisamente cuando **no** hay contrato de catering vigente: no hay agregado al que pertenecer. Coste: la misma ficción de arriba. |
| **`Contrato` y `Factura` se escriben en una sola transacción**, aunque sean dos agregados | Consistencia eventual: crear el contrato y facturar después, por política | RN-05 exige que no exista un contrato sin factura **ni por un instante**. La regla de negocio pesa más que la heurística «un agregado por transacción». Coste de la alternativa: una ventana en la que un contrato existe sin documento, visible en `GET /api/contratos`. |
| **`LineaFactura` es entidad hija con `LineaFacturaId`**, mapeada con `HasMany(typeof(LineaFactura), "_lineas")` + `Ignore(f => f.Lineas)` | `OwnsMany(f => f.Lineas)` con clave sombra `int` autogenerada | La convención de colecciones y la de claves (§14.4) piden `HasMany(typeof(...), "_lineas")` + `Ignore` y `ValueGeneratedNever()`. Coste de la alternativa: contradice dos convenciones y hace la línea irreferenciable desde fuera. |
| **La colección de líneas se modela aunque hoy toda factura tenga una sola** | Un único campo `importe` en `Factura` | C11 se enuncia sobre la **suma de las líneas**: con un campo único no hay nada que cuadrar y RN-25 pierde su objeto. Coste: un documento fiscal que no puede detallar qué se cobró. |
| **Subtotal, impuesto y total siempre calculados; el impuesto se redondea una sola vez sobre el subtotal ya sumado** | (a) Recibirlos como entrada · (b) Redondear línea a línea | (a) permite emitir una factura cuyo total no corresponde a sus líneas, y el error se descubre cuando ya se cobró. (b) acumula desviaciones de céntimos y rompe `subtotal + impuesto = total`. |
| **Tasa de impuesto configurable (`FacturacionOptions`, 13 % por defecto)** | Constante `0.13m` en el dominio | La normativa tributaria cambia y no debería exigir recompilar (RN-25). Coste de la alternativa: un despliegue por cada cambio de alícuota. |
| **La tasa aplicada no se persiste como columna** | Columna `tasa_impuesto` en `facturas` | Los tres importes guardados la hacen reconstruible. Coste de la alternativa: una columna que ninguna consulta lee y que puede desincronizarse de los importes reales. |
| **`ServicioCatalogo` es un agregado y el contrato copia el precio** | El contrato referencia el servicio del catálogo por id | Un cambio de precio alteraría retroactivamente contratos ya emitidos y facturados (RN-26). Coste: el histórico financiero deja de ser estable. |
| **La vigencia del catering se deriva del plan activo** | El personal comercial elige las fechas al contratar | Permitiría vender días de catering sin recetas asignadas y desalinearía el calendario de BC4 respecto del plan de BC2 (RN-01b). El comando **ni siquiera acepta el dato**: lo que no se puede enviar no se puede violar. |
| **RN-06 se lee de forma binaria: con catering vigente nunca se cobra** | Un contador de evaluaciones incluidas: 1 cada 15 días, 2 cada 30, y cobrar el excedente | El enunciado condiciona el cobro a **haber contratado o no** el catering, no a un cupo. Coste de la alternativa: un contador que hay que sincronizar con BC1, que nadie pidió, y facturas que el paciente no reconoce. |
| **Una `QUINCENAL` nunca genera cobro, ni siquiera sin catering** | Cobrarla cuando no hay catering, por simetría con `CONTROL` | Una quincenal solo existe dentro de un catering vigente; BC1 lo garantiza con `P7_QUINCENAL_REQUIERE_CATERING`. Una quincenal sin catering es un dato inconsistente del upstream, no una venta. Coste: convertir el error de otro contexto en una factura al paciente. |
| **No cobrar es un efecto nulo, no un error** | Lanzar un error cuando la evaluación no genera cobro | El manejador procesa un hecho ya ocurrido en BC1; BC3 no puede rechazarlo por una decisión comercial propia, y un error mandaría el mensaje a la DLQ sin que haya nada que revisar. |
| **C10 se comprueba antes que cualquier otra condición** | Comprobar el duplicado al final, junto al resto | El reproceso no debe consultar la vigencia del catering: si esa vigencia cambió entre las dos entregas, el resultado dependería del momento de la reentrega. Coste: idempotencia que solo funciona si nada cambió alrededor. |
| **Idempotencia propia por detección explícita solo en `evaluacion.registrada`** (el inbox protege a los cinco mensajes) | Detectar duplicados también en los manejadores de la réplica | Los de la réplica son operaciones absolutas (*last-write-wins*): reprocesarlos deja el mismo estado (M6). Coste de la alternativa: código de detección que no protege nada que el inbox y la clave primaria no protejan ya. |
| **`C13`: el pago debe cubrir exactamente el total, en su misma moneda** | Aceptar cualquier monto y marcar la factura pagada | RN-18 fija pago al contado y sin cuotas. Sin esta comprobación se registra un pago de 1 BOB contra una factura de 5 085 BOB y la factura queda `PAGADA`: un descuadre contable silencioso que ninguna otra regla detecta. Vive en el handler porque cruza `Contrato` y `Factura`. |
| **`RegistrarPagoControlCommand` no lleva monto** | Simetría con el pago del contrato | El importe del control ya está calculado en su factura y nadie lo teclea; pedirlo solo abre la puerta a un descuadre. |
| **C8 no revierte un pago** | Anular siempre la factura al cancelar el contrato | Anular una factura cobrada exige una nota de crédito y un flujo de devolución, fuera de alcance. Coste: un cobro registrado que desaparece del sistema sin contrapartida. |
| **`COMPLETADO` se deriva para leer y lo materializa un proceso diario** | (a) Derivarlo siempre, sin materializar nunca · (b) Solo el cierre perezoso al recontratar | (a) impide el índice único filtrado que respalda C3 / RN-19 (§14.3). (b) dejaría `contrato.completado` sin emitirse a tiempo, y ese evento tiene consumidor (BC4 cierra el calendario): con (b) el evento solo salía si el paciente recontrataba, es decir, casi nunca. El job `TareasProgramadas` corre una vez por día de La Paz; el cierre al recontratar queda como red de seguridad para el índice. |
| **Saga orquestada por BC3 para contratar catering** | (a) Contrato `ACTIVO` y factura al contratar, sin esperar a BC4 · (b) Coreografía sin dueño | (a) dejaba contratos y facturas de catering que BC4 no podía cumplir (duración inválida, calendario solapado) sin compensación. (b) no tiene quien decida el TIMEOUT. BC3 orquesta porque es dueño del contrato y de la factura: espera `calendario.creado` o `calendario.rechazado` y anula por TIMEOUT (10 min, `Saga:TimeoutMinutos`). La factura se emite al confirmar para no tener que compensarla. |
| **`CANCELADO` se almacena** | Derivarlo también | Cancelar es una decisión, no el paso del tiempo: no hay nada que calcular. |
| **C3 se respalda con índice único filtrado, y los vencidos se cierran antes de recontratar** | Índice **no** único, con C3 garantizada solo en el handler | El respaldo físico de RN-19 es el índice único filtrado de §14.3. El argumento contra el índice único —un contrato vencido conservaría `ACTIVO` para siempre y bloquearía la recontratación— es correcto en el diagnóstico, pero la solución no es renunciar al índice: es **eliminar la causa** con C12. Coste de la alternativa: la carrera entre dos contrataciones concurrentes queda sin cubrir. |
| **Índice único filtrado `UNIQUE (tipo) WHERE activo = true` en el catálogo** | Ninguna restricción; el handler resuelve por tipo y toma el primero | `GetByTipoAsync` debe ser determinista. Coste de la alternativa: con dos servicios activos del mismo tipo, el precio contratado depende del orden de inserción. |
| **`Money` valida la moneda en el propio VO** | Validarla en el handler, o aceptar cualquier código ISO | Esta validación es responsabilidad de este microservicio, el único que maneja montos, y del VO. Un `Money` mal formado no debe llegar a existir. Coste de la alternativa: una factura en una moneda que ningún consumidor sabe interpretar, detectada aguas abajo. |
| **`Money` se mapea a dos columnas con `OwnsOne`** | Una sola columna `numeric` con la moneda implícita | Convención de owned types (§14.4). Un importe sin moneda es un dato corrupto en el único microservicio que maneja dinero. |
| **Todo VO de varios campos expone `Clonar()` y se clona al cambiar de dueño** | Reutilizar la misma instancia de `Money` entre catálogo, contrato y línea | Un owned type compartido entre dos dueños corrompe silenciosamente `SaveChanges` (§14.4): las columnas quedan en `null` para todos menos uno y **ningún test en memoria lo detecta**. |
| **`Factura.ReferenciaId` es un `Guid` crudo** | (a) Un ID tipado · (b) Dos columnas nulables `contrato_id` y `control_id` | (a) no existe: es un `ContratoId` **o** un `ControlId`, y un tipo único acoplaría `Factura` a los dos agregados. (b) permite el estado imposible «ninguna de las dos». `Origen` desambigua siempre y es obligatorio. |
| **Réplicas locales alimentadas por eventos** | Consultar a BC1 y BC2 por HTTP al contratar | Acoplaría el acto de cobrar a la disponibilidad de otros microservicios: el peor momento posible para una dependencia síncrona. Coste: si BC1 cae, no se puede facturar. |
| **Los eventos entrantes se deserializan tipados** (`Contacto`, y el detalle del plan en el record histórico `PlanAlimenticioAsignadoIntegrationEvent`) | Aceptarlos como `JsonElement` opaco | Un cambio del contrato pasaría desapercibido hasta fallar en ejecución en vez de romper la compilación. |
| **El evento de dominio tiene payload propio, distinto del de integración** | Que el evento de dominio ya incluya `pacienteNombre`, `moneda` y `duracionDias` nulable | El dominio no tiene acceso a réplicas de otros contextos ni conoce las reglas de nulidad del contrato externo. `Application` compone (§8.3). Coste: un agregado que depende de un read model. |
| **El read model se persiste con su propio `SaveChangesAsync`, fuera del `UnitOfWork`** | Pasarlo por el `UnitOfWork` | `PacienteConocido` no es un agregado y no emite eventos de dominio: el recorrido del `ChangeTracker` en busca de eventos no le aporta nada. |
| **El «hoy» sale de un `TimeProvider` en `America/La_Paz` y entra al dominio como parámetro** (D7) | Inyectar un `IClock` en cada agregado, o usar `DateTime.Now` dentro del dominio | El dominio se prueba con fechas fijas y el «hoy» de negocio no depende de la zona horaria del servidor. Coste de la alternativa: ceremonia sin cobertura añadida, o lógica temporal no determinista. |
| **El `tipo` de `EvaluacionRegistrada` se compara sin distinguir mayúsculas** | Comparación exacta contra el literal `"CONTROL"` | Un evento de otro contexto no debe dejar de cobrarse por la caja de las letras. Coste de la alternativa: `"Control"` no genera factura y el fallo es invisible: responde 200. |
| **`TipoEvaluacion` no se modela como enum de BC3** | Declararlo en `Domain/Shared/Enums.cs` | Es vocabulario de BC1. Coste de la alternativa: dos propietarios del mismo enum y dos listas que sincronizar. |
| **Todo happy path devuelve 200 con el recurso, incluidos los POST de creación y los comandos** | `201 Created` con `Location`; `204` o `{ id }` en los comandos | A5 impone la convención uniforme en los seis microservicios: el cliente recibe el estado resultante sin un segundo GET y cada recurso tiene una sola forma. Coste de la alternativa: seis criterios distintos de semántica REST en la misma entrega. |

---

**Convenciones técnicas que condicionan el código de este servicio.** Se fijan en las reglas comunes (`CLAUDE.md`) y se listan aquí porque afectan a lo que BC3 escribe.

| Decisión | Qué implica aquí | Dónde se desarrolla |
|---|---|---|
| **MediatR pineado en 12.5.0** | Última versión bajo MIT; 13+ exige licencia y la avisa en cada `dotnet build`. `Joseco.DDD.Core` 1.0.2 depende de `MediatR.Contracts` 2.0.1, de la rama 12 | `Contratos.Application.csproj` |
| **`Microsoft.Bcl.Cryptography` fijado en 10.0.16** | Es transitivo de `JwtBearer` (IdentityModel 8.x pide 10.0.2, vulnerable: GHSA-jhxf-6qff-p2jg, `NU1903`). La referencia directa sube la versión resuelta en la API y en los tests de integración; se quita cuando IdentityModel dependa de una versión corregida | `Contratos.WebApi.csproj` |
| **Ningún evento de integración depende de `OccuredOn`** | El núcleo lo fija con `DateTime.Now` (hora local) y no se puede modificar; las fechas de los eventos salen del `TimeProvider` (D7) | §9.3 |
| **Nunca `Parse`, siempre `TryParse`** | Ninguna conversión de texto a enum, número, `Guid` o fecha lanza una excepción nativa: la conversión fallida lanza `DomainException` con código de catálogo | §13.5 |
| **El middleware traduce `ArgumentException` a 400 `VALOR_INVALIDO`** | Red de seguridad para el `ArgumentException` que lanza `Entity(Guid.Empty)` desde el núcleo, que no se puede modificar | §13.5 |

## 19. Desviaciones conocidas

Las que existen entre este documento, las reglas comunes y el código, aceptadas con su motivo.

| # | Qué dice la regla o el documento | Qué hace el código | Acción |
|---|---|---|---|
| **DV-1** | K3: ninguna dependencia muerta sin documentar | `PlanAlimenticioAsignadoIntegrationEvent` (y su `JsonTests`) no lo consume ningún manejador: el plan llega por `plan_nutricional.creado`, que envía `ProcesarPlanAsignadoCommand` | Documentada aquí (§21.2). Retirarlo exige decidirlo antes en el catálogo de eventos (G2) |
| **DV-2** | `Moneda` figura como enumeración cerrada `{ BOB, USD }` (§5.5) | `moneda` de `FacturaEmitida` viaja como `string`: se sigue el contrato publicado, no el enum | Decisión registrada (§9.1). No cambia sin que el catálogo lo pida |
| **DV-3** | Una prueba de contrato por evento publicado o consumido (K4) | No se usa Pact: los contratos se verifican con pruebas de serialización (`tests/Contratos.Application.Tests/EventosJson`) y con las pruebas de los manejadores y de la saga (§15.3) | Aceptada: BC3 solo habla por el bus y no expone HTTP a otros servicios |
| **DV-4** | D2: un recurso inexistente con id bien formado en el cuerpo responde 400 `<ENTIDAD>_NO_ENCONTRADO` | `POST /api/contratos` con un `pacienteId` sin réplica responde 400 `C1_PACIENTE_DESCONOCIDO`, no `PACIENTE_NO_ENCONTRADO` | Aceptada: el paciente es una réplica de BC1 que puede no haber llegado todavía, y D2 admite en ese caso un código de invariante (§13.1) |

---

## 20. Fuera de alcance

Lo que este microservicio **no** hace, y por qué.

| Qué queda fuera | Por qué | Qué lo habilitaría |
|---|---|---|
| **Notificación al paciente por factura emitida** | Las notificaciones (HU-12 y HU-43) están fuera del alcance del sistema. `factura.emitida` es informativo (M8) | `factura.emitida` ya se publica con su contrato: basta con que un consumidor externo lo tome. BC3 no cambia una línea |
| **Facturación electrónica ante la administración tributaria**, numeración fiscal correlativa y códigos de control | El caso de estudio no lo menciona. `Factura.Id` es un `uuid`, no un correlativo fiscal | Un adaptador que consuma `factura.emitida` y añada la numeración fiscal como preocupación externa |
| **Notas de crédito, devoluciones y reversión de cobros** | Es exactamente lo que hace que C8 deje intacta una factura ya `PAGADA` | Un tercer valor terminal en `EstadoFactura` y un agregado `NotaCredito`, decididos primero en la raíz |
| **Cuotas, pagos parciales y pasarelas de pago** | RN-18 fija pago único al contado: BC3 **registra que el pago ocurrió**, no lo ejecuta | Un cambio de RN-18. Hoy C13 lo prohíbe explícitamente |
| **Precios diferenciados por duración de catering, descuentos, promociones y paquetes** | La duración no es una elección comercial (RN-01b), así que no es un artículo distinto. El modelo admitiría varios `ServicioCatalogo` de tipo `CATERING`; el negocio no lo pide | Una decisión comercial, sin cambio estructural |
| **Historial de precios del catálogo** | RN-26 ya está garantizada por la copia al contratar: el historial sería auditoría, no invariante | Una colección `CambioPrecio` dentro de `ServicioCatalogo`, alimentada por el evento de dominio `PrecioActualizado` que ya se emite |
| **Emisión del token y gestión de usuarios** | Los emite el API Gateway (`POST /auth/login`); BC3 solo valida el JWT (S2, S6) | — |
| **Frontend** | La app del paciente consume la API (HU-21); construirla no es parte de este alcance | — |

**Historias fuera de alcance:** ninguna de las seis de BC3 (HU-19 a HU-24) lo está. Las dos del sistema que sí lo están —HU-12 y HU-43, ambas de notificaciones— pertenecen a otros contextos.


---

## 21. Integración del Módulo 5

Cómo participa BC3 en el sistema integrado. Las reglas comunes que aplica son M, S y H (`CLAUDE.md`) y los contratos de cada evento son los del catálogo de eventos (§5); aquí solo se describe lo que hace este servicio.

### 21.1 Transporte y plataforma

| Pieza | Implementación en BC3 |
|---|---|
| Publicación (M4) | `OutboxIntegrationEventPublisher` agrega la fila a `outbox_messages` dentro de `UnitOfWork.CommitAsync`, antes de `SaveChangesAsync` (§14.4): el evento se guarda en la misma transacción que los agregados. `OutboxPublisherBackgroundService` ejecuta cada 3 s un ciclo de `ProcesadorOutbox`, que publica en RabbitMQ con *publisher confirms* (`RabbitMqPublicador`, detrás de `IPublicadorOutbox`); el `message_id` es el `Id` de la fila y el `correlation_id` AMQP es el `correlation_id` de la fila (o su `Id` si es una fila anterior a la columna, H3, §21.7) |
| Relay del outbox (M4) | En una transacción toma hasta 20 filas pendientes (`procesado_en` y `fallido_en` nulos) en orden de `ocurrido_en` con `FOR UPDATE SKIP LOCKED`: con varias réplicas cada fila la publica un solo relay. Si el broker no responde (`AsegurarConexion`), corta el ciclo sin contar intentos. Si falla la publicación de una fila con el broker disponible, suma un intento, guarda `ultimo_error` y corta el lote para conservar el orden; al llegar a **10 intentos** marca `fallido_en`, lo registra como error y sigue con la siguiente fila |
| Consumo (M2, M3) | `ConsumidorEventosIntegracion`: exchange topic durable `nurtricenter.events`, cola `ms-contratos.eventos` (`RabbitMq:Cola`), DLX `nurtricenter.events.dlx` y cola `ms-contratos.eventos.dlq`. Enlaza las routing keys de los manejadores registrados (`IManejadorEventoIntegracion`) |
| Inbox (M5, M6) | `ProcesadorMensajeIntegracion` guarda la fila de `eventos_procesados` y el efecto en **una sola transacción** (§21.3). Además cada manejador es idempotente (§9.3) |
| Autenticación (S2, S6, S8) | JWT validado de nuevo en el servicio con `Jwt:Secret`, `Jwt:Issuer` (`nurtricenter-gateway`) y `Jwt:Audience` (`nurtricenter-api`); el rol viaja en el claim `rol` y el paciente en `paciente_id`. `FallbackPolicy` autenticada: solo `/health` es anónimo; un token con más de un `rol` no tiene ninguno (403) |
| Roles (S3) | `ContratosController` y `ControlesController`: `admin`. `PacientesController`: `admin` y `paciente` (con pertenencia, S4). `ServiciosController`: lectura para `admin`, `nutricionista` y `paciente`; escritura solo `admin` |
| Descubrimiento (H1) | Se registra en Consul como `ms-contratos` (`ServiceDiscovery:ServiceId`); el gateway lo expone bajo `/contratos/**` |
| Salud (H2) | `GET /health`, anónimo: comprueba la base (`AddDbContextCheck`) y el broker (`RabbitMqHealthCheck`) y responde el JSON común `{"estado":"DISPONIBLE","componentes":[{"nombre":"baseDeDatos",…},{"nombre":"broker",…}]}`, con 200 o 503 |
| Contenedor | `Dockerfile` y `docker-compose.yml` propios (§17). Migraciones al arrancar con `Database:MigrarAlArrancar=true` |

Los manejadores de `Application/Integracion/Manejadores/` deserializan el payload y envían por MediatR los commands de §10.1 (`Procesar*Command`, `ConfirmarContratoCateringCommand`, `AnularContratoCateringCommand`). No hay endpoints HTTP de integración: el único camino de entrada de eventos es el bus.

### 21.2 Eventos del bus

Los contratos campo a campo son los del catálogo de eventos (§5 y §5.1; no se repiten aquí). Qué hace BC3 con cada uno:

| Routing key | Sentido | Tipo en `Application/IntegrationEvents/` | Qué hace BC3 |
|---|---|---|---|
| `paciente.registrado` | Entra | `PacienteRegistradoIntegrationEvent` | Upsert de la réplica `PacienteConocido` (§9.2) |
| `plan_nutricional.creado` | Entra | `PlanNutricionalCreadoIntegrationEvent` (snake_case) | Envía `ProcesarPlanAsignadoCommand`, que escribe el plan en la réplica (§9.2) |
| `evaluacion.registrada` | Entra | `EvaluacionRegistradaIntegrationEvent` | `ProcesarEvaluacionRegistradaCommand`: control adicional cobrable (C7, C10) |
| `calendario.creado` | Entra (saga) | `CalendarioCreadoIntegrationEvent` (snake_case) | Solo lee `contrato_id`: si viene, `ConfirmarContratoCateringCommand`; si es null (calendario creado por un admin, fuera de la saga) se confirma sin efecto y queda en el inbox; un `contrato_id` vacío incumple el contrato y va a la DLQ |
| `calendario.rechazado` | Entra (saga) | `CalendarioRechazadoIntegrationEvent` (snake_case) | `AnularContratoCateringCommand` con `CALENDARIO_RECHAZADO` |
| `servicio.contratado` | Sale | `ServicioContratadoIntegrationEvent` | Compuesto por `PublicarServicioContratadoHandler` (§8.2) |
| `factura.emitida` | Sale (informativo, M8) | `FacturaEmitidaIntegrationEvent` | `PublicarFacturaEmitidaHandler` |
| `contrato.cancelado` | Sale | `ContratoCanceladoIntegrationEvent` | `PublicarContratoCanceladoHandler` |
| `contrato.completado` | Sale | `ContratoCompletadoIntegrationEvent` | `PublicarContratoCompletadoHandler`; lo dispara el proceso diario |
| `contrato.confirmado` | Sale (informativo, M8) | `ContratoConfirmadoIntegrationEvent` | `PublicarContratoConfirmadoHandler`. La factura viaja aparte en `factura.emitida` |
| `contrato.anulado` | Sale | `ContratoAnuladoIntegrationEvent` | `PublicarContratoAnuladoHandler` |

`PlanAlimenticioAsignadoIntegrationEvent` se conserva como record tipado del plan (con sus tests de serialización), pero no se consume por el bus (§19, DV-1). `fechaConfirmacion` y `fechaAnulacion` son instantes en UTC-4 (`-04:00`, D7) tomados del `TimeProvider`; `fechaCancelacion` es el día de negocio de La Paz (`yyyy-MM-dd`, `ZonaNegocio.Hoy`), como `contrato.completado.fechaFin` y `factura.emitida.fecha`.

### 21.3 Mensajes que no cumplen el contrato y reintentos

Un payload ilegible no llega a ningún handler HTTP, así que no corresponde un código de §13. `ProcesadorMensajeIntegracion` devuelve `AlDeadLetter` y el consumidor lo **rechaza sin reencolar** (`BasicReject`, `requeue: false`): RabbitMQ lo deriva a `ms-contratos.eventos.dlq` para revisarlo a mano (M3). Lo mismo pasa con una regla de negocio que rechaza el mensaje (`DomainException`, p. ej. `CATALOGO_MAL_CONFIGURADO` al procesar `evaluacion.registrada`): es determinista y reintentarla fallaría igual (`InboxAtomicoTests`). Un error transitorio, incluida la carrera de la saga (`DbUpdateConcurrencyException`), por ejemplo que la base no responda, devuelve `Reintentar` (`BasicNack` con reencolado) la primera vez; si el mensaje ya era una reentrega (`Redelivered`) y vuelve a fallar, también va a la DLQ. Esta regla reemplaza a `TryParse`/`DomainException` solo para la entrada por el bus.

**Inbox atómico (M5).** `ProcesadorMensajeIntegracion` abre una transacción, ejecuta el manejador (que hace sus propios `SaveChanges` con el mismo `DbContext`), agrega la fila de `eventos_procesados` y confirma todo junto. Si el proceso cae entre el efecto y la marca, no queda ninguno de los dos y el mensaje se reprocesa limpio. El consumidor traduce el resultado (`Confirmado`, `Duplicado`, `AlDeadLetter`, `Reintentar`) a ack, reject o nack. Si el mensaje no trae `message_id`, el consumidor usa el SHA-256 de la routing key y el cuerpo. Lo prueba F4-InboxAtomico. El consumidor también pasa la propiedad AMQP `correlation_id`, que el procesador establece como contexto de todo el procesamiento (§21.7).

### 21.4 Saga de contratación de catering

BC3 orquesta; el contrato de los mensajes es el del catálogo de eventos §5.1.

1. `POST /api/contratos` con `CATERING` crea el contrato en `PENDIENTE_CONFIRMACION` **sin factura** y publica `servicio.contratado`. La respuesta trae `facturaId: null`.
2. BC4 intenta crear el calendario:
   - `calendario.creado` con `contrato_id` ⇒ `ConfirmarContratoCateringCommandHandler` emite la factura con el precio congelado y pasa el contrato a `ACTIVO` en un solo commit ⇒ `factura.emitida` + `contrato.confirmado`.
   - `calendario.rechazado` ⇒ `AnularContratoCateringCommandHandler` pasa el contrato a `ANULADO` ⇒ `contrato.anulado` con `CALENDARIO_RECHAZADO`.
3. `TareasProgramadasBackgroundService` (cada `Tareas:IntervaloSegundos`, 60 por defecto) anula con `TIMEOUT` los pendientes creados hace más de `Saga:TimeoutMinutos` (10 por defecto) ⇒ `contrato.anulado`.

**Idempotencia.** Una respuesta sobre un contrato desconocido o que ya no está pendiente no tiene efecto (M6): un `calendario.creado` que llega después del TIMEOUT no revive el contrato ni lo factura, porque BC4 ya recibió `contrato.anulado` y descarta el calendario. La carrera entre una respuesta y el TIMEOUT la resuelve el token de concurrencia `xmin` (§7.1).

**`EVALUACION` y `ASESORAMIENTO` no pasan por la saga**: se confirman y facturan al contratar. Mientras un catering está pendiente, no admite pago ni cancelación (409 `C14_*`) y ocupa el lugar de C3. La prueba de punta a punta del gateway (`flujo-e2e.ps1`, paso 5) confirma el catering `ACTIVO` con factura.

### 21.5 Proceso programado y reloj (D7)

- `TareasProgramadasBackgroundService` (Infrastructure) corre con un `PeriodicTimer`. En cada ciclo envía `AnularContratosSinRespuestaCommand`; una vez por día de La Paz (al arrancar y cuando cambia la fecha) envía `CompletarContratosVencidosCommand`. Cada comando corre en su propio scope y commit, y si falla se reintenta en el ciclo siguiente. Se desactiva con `Tareas:Habilitado=false` (los tests lo disparan a mano).
- El «hoy» del negocio sale de `ZonaNegocio.Hoy(TimeProvider)` en `America/La_Paz` (UTC-4, sin horario de verano; si el sistema no trae la base IANA se usa el desplazamiento fijo). `TimeProvider.System` se registra en `Program.cs` y los tests lo reemplazan por un reloj fijo (`RelojFijo`). Ningún handler usa `DateTime.Now` ni `DateTime.UtcNow`; solo queda la marca técnica `ocurrido_en` del outbox y las del broker.

### 21.6 Flujos de integración probados (`tests/Contratos.IntegrationTests`)

PostgreSQL real con Testcontainers y `WebApplicationFactory`, sin broker ni Consul. `dotnet test --filter Capa=Integracion` (requiere Docker).

| Flujo | Qué prueba |
|---|---|
| F4-InboxAtomico | Un manejador que escribe y falla no deja ni efecto ni marca; el duplicado se ignora; un payload roto va a la DLQ |
| F5-SagaCatering | Pendiente sin factura; `calendario.creado` ⇒ `ACTIVO` + factura + `contrato.confirmado`; repetido no factura dos veces; sin `contrato_id` ⇒ confirmado sin efecto; `calendario.rechazado` ⇒ `ANULADO`; TIMEOUT y calendario tardío; cierre diario ⇒ `contrato.completado` |
| F6-Errores | Catálogo genérico (D2.1): 400 `SOLICITUD_INVALIDA` (JSON, enum con su campo, `desde`/`hasta` ausentes o mal formados en `GET /api/contratos`), 400 `ID_INVALIDO` (ruta y `Guid.Empty`), 400 `*_NO_ENCONTRADO` con id bien formado, 404 solo para un path, 405, 415, 401, 403, 409 al pagar un pendiente y 409 C3 con un pendiente; `MiddlewareDeErroresTests`: 413, concurrencia, `VALOR_INVALIDO`, 400 de rango, 503 y 500 con sus mensajes |
| F7-Auditoria | Fechas de creación y modificación en `-04:00`, también cuando solo cambia un objeto de valor owned (precio, pago) |
| F8-Pertenencia | Facturas y controles con rol `paciente`: propio 200, ajeno, sin `paciente_id` u otro rol 403 `ACCESO_DENEGADO`, `admin` 200 |
| F9-Respuestas | A5: crear, actualizar, desactivar, contratar, pagar, cancelar y pagar un control responden 200 con el recurso de su GET; `/health` anónimo con la base y el broker, 503 con el broker caído; un token con varios `rol` ⇒ 403; sin token, un path sin atributo ⇒ 401 (`FallbackPolicy`) |
| F10-Outbox | Con el publicador real (`OutboxIntegrationEventPublisher`, no el de captura): contratar catering guarda el contrato y una sola fila `servicio.contratado` pendiente (`ProcesadoEn` nulo) con `contratoId`, `pacienteId` y `tipoServicio` del contrato; un 409 C3 no escribe ninguna fila |
| F11-RelayOutbox | `ProcesadorOutbox` con un publicador falso: una fila que falla siempre se marca `fallido_en` al décimo intento y la siguiente se publica; con el broker caído no suma intentos; un fallo suma un intento, guarda `ultimo_error` y no publica las siguientes; dos ciclos concurrentes publican cada fila una sola vez; el publicador recibe el `correlation_id` de la fila, o el `Id` de la fila si es nulo (H3) |
| F12-Correlacion | H3: `X-Correlation-Id` válido vuelve igual en la respuesta; ausente o inválido (espacios, 65 caracteres) se reemplaza por uno válido; un 401 también lo trae. La fila de outbox guarda el id del contexto (y uno nuevo sin contexto); un `POST /api/contratos` con la cabecera deja ese id en `servicio.contratado`; `calendario.creado` con `correlation_id` X deja X en `contrato.confirmado` y `factura.emitida`; sin `correlation_id` válido, `contrato.anulado` hereda el `message_id`; el ciclo del job de TIMEOUT abre un id propio aunque haya otro en el contexto. `ContextoDeCorrelacionTests` (unitarios): formato, `Nuevo` y restauración al liberar |

El 503 `SERVICIO_NO_DISPONIBLE` de una base detenida se prueba sobre el middleware (`MiddlewareDeErroresTests`), no con la base real detenida.

### 21.7 Correlation id de punta a punta (H3)

| Punto | Implementación en BC3 |
|---|---|
| Contexto | `Infrastructure/Correlacion/ContextoDeCorrelacion`: `AsyncLocal<string?>`; válido si cumple `^[A-Za-z0-9._-]{1,64}$`; uno nuevo es un GUID en formato `N` (32 hex). `Establecer(id)` restaura el anterior al liberarse |
| Petición HTTP | `CorrelacionMiddleware`, primero del pipeline (antes de Swagger y de `ExceptionHandlingMiddleware`): toma `X-Correlation-Id` si es válido o genera uno (nunca rechaza), lo establece como contexto, abre un scope de log `CorrelationId` y lo devuelve en `Response.OnStarting`, así también lo traen 401, 403, 404, 413, 415 y 500 |
| Outbox | `OutboxIntegrationEventPublisher` completa `correlation_id = ContextoDeCorrelacion.Actual ?? Nuevo()` (§14.2) |
| Relay | `ProcesadorOutbox` pasa `fila.CorrelationId ?? fila.Id` a `IPublicadorOutbox.PublishRawAsync`; `RabbitMqPublicador` lo pone en `properties.CorrelationId` y el log `[Outbox] Publicado` lo incluye |
| Consumo | `ConsumidorEventosIntegracion` pasa `BasicProperties.CorrelationId` a `ProcesadorMensajeIntegracion.ProcesarAsync`, que usa ese valor si es válido o el `message_id` efectivo, y lo establece (contexto + scope de log) alrededor de inbox, manejador y outbox: en la saga, `contrato.confirmado`, `factura.emitida` y `contrato.anulado` heredan el id de `calendario.*`. El contexto se abre en el procesador y no en el consumidor para poder probarlo sin broker (F12) |
| Job | `TareasProgramadasBackgroundService.EjecutarCicloAsync` abre un id nuevo por ejecución: el `contrato.anulado` por TIMEOUT y el `contrato.completado` del cierre diario lo llevan |
| Logs | `Logging:Console:FormatterName = simple` y `Logging:Console:FormatterOptions:IncludeScopes = true`: las líneas de la petición, del mensaje y del ciclo del job llevan `CorrelationId` |
