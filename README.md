# ms-contratos-facturacion

Microservicio **BC3 — Contratos y Facturación** del sistema **NUR-TRICENTER**: .NET 10,
PostgreSQL, RabbitMQ (Outbox e Inbox), registrado en Consul como `ms-contratos` y
publicado por el API Gateway.

## 1. Qué es

`ms-contratos-facturacion` gestiona el catálogo de servicios, contrata en
nombre del paciente y **factura cada contratación**: `EVALUACION` y `ASESORAMIENTO`
en el mismo commit que el contrato; `CATERING` cuando ms-catering confirma el
calendario (saga de contratación, `docs/DESIGN.md` §21.4).

Es un **subdominio genérico** — contratar, facturar y cobrar es un problema
que el mercado ya resolvió, no aporta ventaja competitiva propia — pero es
**el contexto que habilita a los demás**: el evento `ServicioContratado` que
publica dispara la consulta inicial en BC1 (Gestión de Pacientes), la
creación del plan alimenticio en BC2 (Planificación Nutricional) y el
calendario de entregas en BC4 (Gestión de Catering). Sin una contratación
registrada aquí, ningún otro contexto tiene por qué actuar.

## 2. Funcionalidades

| HU | Funcionalidad |
|---|---|
| **HU-19** | Registrar la contratación de un servicio para un paciente y generar automáticamente su factura. |
| **HU-20** | Gestionar el catálogo de servicios y sus precios para mantenerlos actualizados. |
| **HU-21** | Consultar las facturas emitidas de un paciente, para llevar un registro de sus gastos. |
| **HU-22** | Registrar el pago de un control de seguimiento para pacientes sin catering. |
| **HU-23** | Consultar el listado de contratos activos por período, para análisis financiero. |
| **HU-24** | Generar automáticamente el cobro de un control adicional cuando un nutricionista programa una evaluación a un paciente sin catering vigente. |

## 3. Arquitectura

Cuatro capas, cada una con su responsabilidad y sin mezclarse:

| Capa | Contenido |
|---|---|
| `Contratos.Domain` | Los cuatro agregados, la entidad hija, los value objects (`Money` primero) y los catálogos de error `*Errors`. Solo referencia `Joseco.DDD.Core`. |
| `Contratos.Application` | Commands, queries (records), handlers, políticas, `IntegrationEvents/` (entrantes y salientes), `ReadModels/` y los puertos (`IContratoRepository`, `IFacturaRepository`, etc.). |
| `Contratos.Infrastructure` | `DbContext`, configuraciones EF Core, repositorios, `PacienteConocidoStore`, `UnitOfWork`, `Queries/` (los handlers de las queries) y el publicador de eventos de integración. |
| `Contratos.WebApi` | Controllers, `Program.cs` y el middleware de traducción de excepciones a HTTP. |

**Regla de dependencias**, verificada contra las referencias reales de cada
`.csproj`:

- `Contratos.Domain` no referencia ningún otro proyecto propio.
- `Contratos.Application` → `Contratos.Domain`.
- `Contratos.Infrastructure` → `Contratos.Application` (y a `Domain` solo
  transitivamente).
- `Contratos.WebApi` → `Contratos.Application` **y** `Contratos.Infrastructure`,
  las dos directamente: `Program.cs` registra MediatR escaneando ambos
  ensamblados (`typeof(ContratarServicioCommand).Assembly` y
  `typeof(ContratosDbContext).Assembly`), porque los `record` de las queries
  viven en Application pero sus handlers en `Infrastructure/Queries/`.

```mermaid
graph LR
    WebApi["Contratos.WebApi"] --> Application["Contratos.Application"]
    WebApi --> Infrastructure["Contratos.Infrastructure"]
    Infrastructure --> Application
    Application --> Domain["Contratos.Domain"]
    Domain --> Core["Joseco.DDD.Core"]
```

Las flechas se leen "depende de". Ninguna capa depende de una capa que la
envuelve: `Domain` no conoce EF Core, HTTP ni MediatR (salvo los
`record : DomainEvent`), y `Application` no conoce PostgreSQL ni ASP.NET Core.

## 4. Diagrama de clases del dominio

Solo la capa `src/Contratos.Domain`: los cuatro agregados, la entidad hija,
los value objects y las enumeraciones, tal como existen en el código.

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
        +FacturaId FacturaId
        +Pago Pago
        +Contratar(contratoId, pacienteId, servicio, vigencia, facturaId)$ Contrato
        +RegistrarPago(pago) void
        +Cancelar() void
        +Completar(hoy) void
        +EstadoDerivado(hoy) EstadoContrato
        +EstaVigente(hoy) bool
        +EsCatering() bool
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
        +Emitir(pacienteId, origen, referenciaId, detalles, pctImpuesto)$ Factura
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
        +Crear(tipo, nombre, precio)$ Servicio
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
        +Crear(fecha, monto, referencia)$ Pago
        +Clonar() Pago
    }

    class TipoServicio {
        <<Enumeration>>
        EVALUACION
        ASESORAMIENTO
        CATERING
    }

    class EstadoContrato {
        <<Enumeration>>
        ACTIVO
        COMPLETADO
        CANCELADO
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

    ServicioCatalogo "1" *-- "1" Money : PrecioVigente
    ServicioCatalogo "1" ..> "1" TipoServicio : Tipo
    ServicioCatalogo "1" ..> "0..*" Servicio : produce copia congelada

    Contrato "1" *-- "1" Servicio : Servicio
    Contrato "1" *-- "1" Vigencia : Vigencia
    Contrato "1" *-- "0..1" Pago : Pago
    Contrato "1" ..> "1" EstadoContrato : Estado
    Contrato "1" ..> "1" Factura : FacturaId

    Factura "1" *-- "1..*" LineaFactura : Lineas
    Factura "1" *-- "3" Money : Subtotal Impuesto Total
    Factura "1" ..> "1" EstadoFactura : Estado
    Factura "1" ..> "1" OrigenFactura : Origen

    LineaFactura "1" *-- "1" Money : PrecioUnitario

    ControlAdicional "1" *-- "1" Money : Cobro
    ControlAdicional "1" ..> "1" Factura : FacturaId

    Servicio "1" *-- "1" Money : Precio
    Servicio "1" ..> "1" TipoServicio : Tipo
    Pago "1" *-- "1" Money : Monto
```

**Notas de lectura.** El rombo lleno (`*--`) es composición dentro del límite
del agregado; la flecha punteada (`..>`) es referencia por identificador o
dependencia de tipo, nunca una relación de objetos entre agregados —
`Contrato ..> Factura` es un `FacturaId`, no una instancia de `Factura`. Los
IDs tipados (`ContratoId`, `FacturaId`, `PacienteId`, etc.) no se dibujan como
clases aparte: son `sealed record` de un solo campo `Guid` y aquí se muestran
como el tipo de cada atributo, igual que en el código. `Moneda` tampoco es una
clase: es un conjunto cerrado de códigos (`{ BOB, USD }`) validado dentro del
propio `Money`, no un enum de C#. `PacienteConocido` (read model de
`Contratos.Application`) y los eventos de dominio quedan fuera a propósito:
esta es solo la capa `Contratos.Domain`.

## 5. Invariantes (C1–C23)

Las de la primera tabla se hacen cumplir dentro de `Contratos.Domain`. Las de la segunda son de
**orquestación** (§6.1 de `docs/DESIGN.md`): cruzan agregados, el repositorio
o la réplica `PacienteConocido`, y ningún agregado puede garantizarlas por sí
solo — viven en `Contratos.Application`.

### Invariantes de dominio

| Código | RN | Regla de negocio | Dónde se hace cumplir |
|---|---|---|---|
| **C6** | RN-18 | `Factura` pasa a `PAGADA` o `ANULADA` solo desde `EMITIDA`; ambos son terminales. | Agregado `Factura` |
| **C11** | RN-25 | Subtotal, impuesto y total **se calculan siempre**; ningún importe se recibe desde fuera. | Agregado `Factura` |
| **C4** | RN-01b, RN-01 | El contrato de catering dura 15 o 30 días; su vigencia se deriva del plan activo replicado. | Agregado `Contrato` (`ContratarCatering`) |
| **C12** | RN-20 | Un contrato se completa solo si estaba `ACTIVO` y su vigencia ya terminó. Lo materializa el proceso diario; al recontratar queda como red de seguridad. | Agregado `Contrato` |
| **C13** (unicidad) | RN-18 | Un contrato registra a lo sumo un `Pago`. | Agregado `Contrato` |
| **C14** | RN-20 | `CANCELADO` es terminal: no admite pago ni una segunda cancelación. | Agregado `Contrato` |
| **C15** | RN-26 | El contrato copia el precio vigente del catálogo; el catálogo exige nombre y solo cambia precio si está activo. | Agregado `ServicioCatalogo` |
| **C17** | RN-01 | Vigencia coherente: `FechaFin = FechaInicio + DuracionDias − 1`. | VO `Vigencia` |
| **C18** | RN-25, DESIGN.md §5.4 | `Money` nunca negativo, moneda en la lista cerrada `{ BOB, USD }`, solo se suma entre la misma moneda. | VO `Money` |
| **C19** | RN-25 | `LineaFactura` exige concepto y `Cantidad > 0`; su `Subtotal` se calcula, nunca se recibe. | Entidad `LineaFactura` |
| **C20** | RN-18 | `Pago` exige `Monto > 0`; una referencia nula se normaliza a cadena vacía. | VO `Pago` |
| **C21** | RN-06, RN-18 | `ControlAdicional` nace con `Cobro > 0` y sin pagar; se paga una sola vez. | Agregado `ControlAdicional` |
| **C22** | — | Ningún identificador tipado admite `Guid.Empty`. | VOs de ID |
| **C23** | RN-05, RN-19 | Saga de catering: el catering nace `PENDIENTE_CONFIRMACION` y se confirma (`ACTIVO`) o se anula (`ANULADO`) una sola vez. | Agregado `Contrato` |

### Invariantes de orquestación (Application)

| Código | RN | Regla de negocio | Dónde se hace cumplir |
|---|---|---|---|
| **C1** | RN-05 | Solo se contrata para un paciente conocido (réplica `PacienteConocido`). | `ContratarServicioCommandHandler` |
| **C2** | RN-03, RN-01b | Contratar `CATERING` exige plan alimenticio activo replicado. | `ContratarServicioCommandHandler` |
| **C3** | RN-19 | Máximo un contrato `CATERING` `ACTIVO` o `PENDIENTE_CONFIRMACION` por paciente, con solape de vigencia; no aplica a `EVALUACION` ni `ASESORAMIENTO`. | `ContratarServicioCommandHandler` + índice único en base de datos |
| **C5** | RN-05 | Toda contratación emite su factura en un solo commit: `EVALUACION` y `ASESORAMIENTO` al contratar, `CATERING` al confirmarse. | `ContratarServicioCommandHandler`, `ConfirmarContratoCateringCommandHandler` + `UnitOfWork` |
| **C7** | RN-06 | Se genera `ControlAdicional` cobrable solo si la evaluación es `CONTROL` y el paciente no tiene catering vigente ese día. | `ProcesarEvaluacionRegistradaCommandHandler` |
| **C8** | RN-18 | Cancelar un contrato anula su factura solo si sigue `EMITIDA`. | `CancelarContratoCommandHandler` |
| **C9** | RN-01 | No se contrata un servicio inactivo en el catálogo. | `ContratarServicioCommandHandler` |
| **C10** | DESIGN.md §9 | Máximo un `ControlAdicional` por `evaluacionId`. | `ProcesarEvaluacionRegistradaCommandHandler` + índice único en base de datos |
| **C13** (monto exacto) | RN-18 | El pago cubre exactamente el total de la factura, en su misma moneda. | `RegistrarPagoCommandHandler` |
| **C16** | RN-12, DESIGN.md §9.4 | `pacienteNombre` y `nroIdentificacion` salen de la réplica local, nunca de una consulta a BC1. | `PublicarServicioContratadoHandler` |

## 6. Endpoints de la API

Controllers finos que arman el command o la query y lo envían por MediatR.
Convención de toda la API (A5 y D2.1):

- **Todo happy path responde `200 OK` con cuerpo JSON** (sin `201` ni `204`). Una creación o un comando devuelven
  el recurso tal como lo devuelve su lectura: `ServicioDto`, `ContratoDetalleDto` o `ControlDto`.
- Un id mal formado o vacío es 400 `ID_INVALIDO`; un id bien formado que no existe es 400 con el código de su
  entidad (`CONTRATO_NO_ENCONTRADO`); **404 solo para un path que no existe**.
- Los casos genéricos (413, 415, concurrencia, base caída, error interno) usan el catálogo común de
  `docs/DESIGN.md` §13.4.
- Todo endpoint exige token salvo `/health`, y un token con más de un `rol` no tiene ninguno (403).

Los errores comparten un único formato:

```json
{ "codigo": "C3_CATERING_YA_ACTIVO", "mensaje": "El paciente ya tiene un contrato de catering activo y vigente." }
```

### Roles por endpoint (S3)

El rol viaja en el claim `rol` del JWT que emite el API Gateway, y el servicio vuelve a validar el token.
El gateway aplica la misma matriz de roles antes de reenviar.

| Método y ruta | Roles |
|---|---|
| `GET /api/servicios` | admin, nutricionista, paciente |
| `POST /api/servicios`, `PUT /api/servicios/{id}/precio`, `DELETE /api/servicios/{id}` | admin |
| Todos los de `/api/contratos` (crear, listar, obtener, pago, cancelar) | admin |
| `POST /api/controles/{id}/pago` | admin |
| `GET /api/pacientes/{pacienteId}/facturas`, `GET /api/pacientes/{pacienteId}/controles` | admin, paciente (con rol `paciente`, solo el propio: claim `paciente_id`; si no, 403 `ACCESO_DENEGADO`) |
| `GET /health` | público (lo consulta Consul): `{"estado":"DISPONIBLE","componentes":[{"nombre":"baseDeDatos",…},{"nombre":"broker",…}]}`, 200 o 503 |

### Catálogo de servicios — `api/servicios` (HU-20)

| Verbo | Ruta | Qué hace |
|---|---|---|
| `POST` | `/api/servicios` | Crea un servicio del catálogo (`CrearServicioCatalogoCommand`) |
| `GET` | `/api/servicios?activos=true` | Lista el catálogo, opcionalmente solo activos (`GetServiciosQuery`) |
| `PUT` | `/api/servicios/{id}/precio` | Actualiza el precio vigente (`ActualizarPrecioCommand`), solo si el servicio está activo |
| `DELETE` | `/api/servicios/{id}` | **Desactiva, no borra** (`DesactivarServicioCommand`) — idempotente |

### Contratos — `api/contratos` (HU-19, HU-23)

| Verbo | Ruta | Qué hace |
|---|---|---|
| `POST` | `/api/contratos` | Contrata un servicio (`ContratarServicioCommand`). EVALUACION y ASESORAMIENTO emiten su factura en el mismo commit; CATERING nace `PENDIENTE_CONFIRMACION` con `facturaId: null` y se factura cuando ms-catering confirma el calendario (saga, `docs/DESIGN.md` §21.4) |
| `POST` | `/api/contratos/{id}/pago` | Registra el pago del contrato (`RegistrarPagoCommand`) — el monto debe coincidir exactamente con el total de la factura (C13) |
| `POST` | `/api/contratos/{id}/cancelar` | Cancela el contrato (`CancelarContratoCommand`); anula la factura solo si sigue `EMITIDA` (C8) |
| `GET` | `/api/contratos?desde=&hasta=&estado=` | Lista contratos por período y estado **derivado** (`GetContratosQuery`) |
| `GET` | `/api/contratos/{id}` | Detalle de un contrato (`GetContratoByIdQuery`). `factura` es `null` mientras el catering está pendiente o si se anuló |

Todas las respuestas GET incluyen `fechaCreacion` y `fechaModificacion` en UTC-4 (`-04:00`). Todo error responde `{ "codigo", "mensaje" }` (`docs/DESIGN.md` §13.4).

### Facturas y controles del paciente — `api/pacientes` (HU-21, HU-22)

| Verbo | Ruta | Qué hace |
|---|---|---|
| `GET` | `/api/pacientes/{pacienteId}/facturas` | Facturas del paciente, de cualquier origen (`GetFacturasByPacienteQuery`) — lista vacía y `200` si no tiene |
| `GET` | `/api/pacientes/{pacienteId}/controles` | Controles adicionales del paciente (`GetControlesByPacienteQuery`) — lista vacía y `200` si no tiene |

### Controles adicionales — `api/controles` (HU-22)

| Verbo | Ruta | Qué hace |
|---|---|---|
| `POST` | `/api/controles/{id}/pago` | Paga el control (`RegistrarPagoControlCommand`), **sin cuerpo**: el importe ya está fijado en la factura del control |

### Integración entrante

El servicio no expone endpoints HTTP de integración (A4): los hechos de otros
contextos llegan por RabbitMQ a la cola `ms-contratos.eventos` (ver §7), con inbox atómico e
idempotencia por `message_id`.

## 7. Eventos de integración

### Publica

| Evento | Destino | Se dispara |
|---|---|---|
| `servicio.contratado` | BC3 → BC4, BC2, BC5 | En el mismo commit que crea el contrato, una sola vez por contrato |
| `factura.emitida` | BC3 → consumidor externo (informativo) | En el mismo commit que emite la factura: contratación, confirmación de un catering y control adicional |
| `contrato.cancelado`, `contrato.completado`, `contrato.confirmado`, `contrato.anulado` | BC3 → BC4 y otros | Al cancelar, al cierre diario por vencimiento y en la saga de catering |

Todos se escriben en `outbox_messages` en la misma transacción que el agregado y un relay los publica en RabbitMQ (exchange `nurtricenter.events`). Cada fila guarda el `correlation_id` de la operación que la escribió (cabecera `X-Correlation-Id` de la petición, `correlation_id` del mensaje consumido o un id nuevo por ejecución del job) y el relay lo publica como propiedad AMQP `correlation_id` (H3, `docs/DESIGN.md` §21.7). Toda respuesta HTTP devuelve `X-Correlation-Id`.

### Consume

| Evento (routing key) | Origen | Qué hace BC3 al recibirlo |
|---|---|---|
| `paciente.registrado` | BC1 → BC3 | Crea o actualiza la réplica `PacienteConocido` con nombre y número de identificación |
| `plan_nutricional.creado` | BC2 → BC3 | Guarda `fechaInicio` y `duracionDias` en la réplica; es lo que después deriva la vigencia del catering (RN-01b) |
| `evaluacion.registrada` | BC1 → BC3 | Si es tipo `CONTROL` y el paciente no tiene catering vigente ese día, genera un `ControlAdicional` cobrable con su factura (HU-24) |
| `calendario.creado`, `calendario.rechazado` | BC4 → BC3 | Confirman (factura y `ACTIVO`) o anulan el catering pendiente (saga de contratación) |

Los contratos campo a campo son los del catálogo de eventos del sistema (§5); su implementación está en `docs/DESIGN.md` §9 y §21.

## 8. Cómo levantarlo

Guía autosuficiente: sirve igual en el monorepo y con este servicio como repositorio propio (Módulo 6).

**Requisitos.** Docker con Compose v2; para desarrollar, .NET 10 SDK. La infraestructura común (Consul,
RabbitMQ, el API Gateway y la red externa `nurtricenter_net`) la levanta el repositorio `ms-api-gateway`
(`docker compose up -d --build` allí, o el sistema completo con `scripts/levantar.ps1`).

**1. Secretos (`.env`, S6).** Nada se versiona ni tiene valor por defecto: sin `.env` el compose no arranca.
En el monorepo, `pwsh -File ms-api-gateway/scripts/generar-env.ps1` lo escribe. A mano:

```bash
cp .env.example .env
```

| Variable | Origen |
|---|---|
| `JWT_SECRET`, `JWT_ISSUER`, `JWT_AUDIENCE` | Copiar del `.env` de `ms-api-gateway`: deben ser idénticas en todo el sistema |
| `RABBITMQ_USER`, `RABBITMQ_PASSWORD` | Copiar del `.env` de `ms-api-gateway` (el usuario lo crea RabbitMQ al iniciar su volumen) |
| `CONTRATOS_DB_PASSWORD` | Propia: letras y dígitos, por ejemplo `openssl rand -base64 24 \| tr -dc A-Za-z0-9` |

La base fija su contraseña al crear el volumen: si se cambia `CONTRATOS_DB_PASSWORD`, hay que recrear el volumen
(`docker compose down -v`, borra los datos).

**2. Docker.**

```bash
docker compose up -d --build   # contratos_db (PostgreSQL 16, host 5435) y la API en el host 5030
```

El servicio se registra en Consul como `ms-contratos` y se usa por el gateway: `http://localhost:5000/contratos/...`
con un token de `POST /auth/login` (claves demo `CLAVE_<ROL>` del `.env` del gateway). El puerto 5030 queda solo
para depurar; también exige token (S2).

**3. En el equipo (desarrollo).**

```bash
docker compose up -d contratos_db
export ConnectionStrings__ContratosDatabase="Host=localhost;Port=5435;Database=contratos_db;Username=postgres;Password=<CONTRATOS_DB_PASSWORD>"   # PowerShell: $env:ConnectionStrings__ContratosDatabase = "..."
dotnet run --project src/Contratos.WebApi   # Development: appsettings.Development.json trae un Jwt:Secret de desarrollo
```

El secreto de `appsettings.Development.json` coincide con el del gateway en Development; los tokens del gateway en
Docker se firman con el `JWT_SECRET` del `.env` (para probarlos en el host: `export Jwt__Secret=<JWT_SECRET>`).

**4. Tests.** No necesitan `.env`: inyectan su propio secreto de prueba.

```bash
dotnet test --filter Capa=Unit           # sin Docker
dotnet test --filter Capa=Integracion    # PostgreSQL real con Testcontainers: necesita Docker
dotnet test                              # todo
```

**5. CI/CD.** El pipeline corre los tests sin secretos y, para desplegar, inyecta como secretos del repositorio
`JWT_SECRET`, `RABBITMQ_USER`, `RABBITMQ_PASSWORD` y `CONTRATOS_DB_PASSWORD` (los mismos nombres del `.env`); `JWT_ISSUER` y
`JWT_AUDIENCE` pueden ser variables comunes.
`dotnet test` corre `tests/Contratos.Domain.Tests` (un test por cada
invariante de dominio, incluido el rechazo de `"EUR"` en `Money`) y
`tests/Contratos.Application.Tests` (orquestación, idempotencia y contratos
de eventos) y `tests/Contratos.IntegrationTests` (flujos F4–F7 contra
PostgreSQL real con Testcontainers: inbox atómico, saga de catering, errores
y auditoría; requiere Docker, `dotnet test --filter Capa=Integracion`). Las migraciones se aplican al arrancar en
`Development` y, en Docker, con `Database:MigrarAlArrancar`.

### Demo

La demo de extremo a extremo vive en el repositorio del API Gateway, no en este servicio: la colección
Postman `NUR-TRICENTER-Defensa` y el script `flujo-e2e.ps1` recorren el camino feliz completo (catálogo, contratación de
`CATERING` con vigencia derivada del plan, pago, cancelación y el cobro automático de un control
adicional, HU-24) y los casos negativos, todos a través del API Gateway.
