# ms-contratos-facturacion

Microservicio **BC3 — Contratos y Facturación** del sistema **NUR-TRICENTER**: .NET 10,
PostgreSQL, RabbitMQ (Outbox e Inbox), registrado en Consul como `ms-contratos` y
publicado por el API Gateway.

## 1. Qué es

`ms-contratos-facturacion` gestiona el catálogo de servicios, contrata en
nombre del paciente y **factura cada contratación**: `EVALUACION` y `ASESORAMIENTO`
en el mismo commit que el contrato; `CATERING` cuando ms-catering confirma el
calendario (saga de contratación, [DESIGN §21.4](docs/DESIGN.md#214-saga-de-contratación-de-catering)).

Es un **subdominio genérico** (contratar, facturar y cobrar es un problema que
el mercado ya resolvió) pero es **el contexto que habilita a los demás**: el
evento `servicio.contratado` que publica hace que BC4 (Gestión de Catering) cree
el calendario de entregas de un `CATERING`, que BC2 (Planificación Nutricional)
habilite la creación de planes con un `ASESORAMIENTO` y que BC5 (Producción)
lo replique. Sin una contratación registrada aquí, ningún otro contexto tiene
por qué actuar.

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

## 4. Modelo de dominio

Cuatro agregados en `src/Contratos.Domain`: `ServicioCatalogo` (catálogo y precio
vigente), `Contrato` (copia congelada del servicio, vigencia y pago único),
`Factura` (con su entidad hija `LineaFactura`; nace de una contratación o de un
control adicional) y `ControlAdicional`. Value objects: `Money` (monto + moneda
`{ BOB, USD }`), `Servicio`, `Vigencia` y `Pago`. El contrato de catering nace
`PENDIENTE_CONFIRMACION` y pasa a `ACTIVO` o `ANULADO` por la saga.

El diagrama de clases, los límites de cada agregado y sus métodos están en
[DESIGN §5](docs/DESIGN.md#5-modelo-de-dominio); las máquinas de estado, en
[DESIGN §7](docs/DESIGN.md#7-máquinas-de-estado).

## 5. Invariantes (C1–C23)

Las de dominio (C4, C6, C11, C12, C13 unicidad, C14, C15, C17–C23) las hace
cumplir `Contratos.Domain`; las de orquestación (C1, C2, C3, C5, C7, C8, C9,
C10, C13 monto exacto, C16) cruzan agregados o la réplica `PacienteConocido` y
viven en los handlers de `Contratos.Application`. Enunciado, dónde vive cada una
y su código de error: [DESIGN §6](docs/DESIGN.md#6-invariantes) y
[§13](docs/DESIGN.md#13-catálogo-de-errores).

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

| Evento | Destino (con efecto) | Se dispara |
|---|---|---|
| `servicio.contratado` | BC4 (`CATERING`), BC2 (`ASESORAMIENTO`), BC5 | En el mismo commit que crea el contrato, una sola vez por contrato |
| `factura.emitida` | Nadie: informativo (M8) | En el mismo commit que emite la factura: contratación, confirmación de un catering y control adicional |
| `contrato.cancelado` | BC4, BC2 (BC6 solo lo registra en el log) | Al cancelar un contrato |
| `contrato.completado` | BC4 | Al cierre diario por vencimiento (proceso programado) |
| `contrato.confirmado` | Nadie: informativo (M8) | Al confirmarse el catering (saga) |
| `contrato.anulado` | BC4, BC5 | Al anular un catering pendiente por rechazo del calendario o TIMEOUT (saga) |

Todos se escriben en `outbox_messages` en la misma transacción que el agregado y un relay los publica en RabbitMQ (exchange `nurtricenter.events`). Cada fila guarda el `correlation_id` de la operación que la escribió y el relay lo publica como propiedad AMQP `correlation_id`; toda respuesta HTTP devuelve `X-Correlation-Id` (H3, [DESIGN §21.7](docs/DESIGN.md#217-correlation-id-de-punta-a-punta-h3)).

### Consume

| Evento (routing key) | Origen | Qué hace BC3 al recibirlo |
|---|---|---|
| `paciente.registrado` | BC1 → BC3 | Crea o actualiza la réplica `PacienteConocido` con nombre y número de identificación |
| `plan_nutricional.creado` | BC2 → BC3 | Guarda `fechaInicio` y `duracionDias` en la réplica; es lo que después deriva la vigencia del catering (RN-01b) |
| `evaluacion.registrada` | BC1 → BC3 | Si es tipo `CONTROL` y el paciente no tiene catering vigente ese día, genera un `ControlAdicional` cobrable con su factura (HU-24) |
| `calendario.creado`, `calendario.rechazado` | BC4 → BC3 | Confirman (factura y `ACTIVO`) o anulan el catering pendiente (saga de contratación) |

Los contratos campo a campo son los del catálogo de eventos del sistema (§5); su implementación está en `docs/DESIGN.md` §9 y §21.

## 8. Cómo levantarlo

Guía autosuficiente para correr este servicio como repositorio propio (Módulo 6).

**Requisitos.** Docker con Compose v2; para desarrollar, .NET 10 SDK. La infraestructura común (Consul,
RabbitMQ, el API Gateway y la red externa `nurtricenter_net`) la levanta el repositorio `ms-api-gateway`
(`docker compose up -d --build` allí, o el sistema completo con `scripts/levantar.ps1` del repo `nurtricenter-sistema-mod-6`).

**1. Secretos (`.env`, S6).** Nada se versiona ni tiene valor por defecto: sin `.env` el compose no arranca.
Para el sistema completo, `pwsh -File scripts/generar-env.ps1` del repo `nurtricenter-sistema-mod-6` escribe un `.env` único con estas mismas variables. A mano:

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

**5. CI/CD.** Un pipeline corre los tests sin secretos y, para desplegar, inyecta como secretos del repositorio
`JWT_SECRET`, `RABBITMQ_USER`, `RABBITMQ_PASSWORD` y `CONTRATOS_DB_PASSWORD` (los mismos nombres del `.env`); `JWT_ISSUER` y
`JWT_AUDIENCE` pueden ser variables comunes. Qué cubre cada proyecto de test (Domain, Application, Integración con los
flujos F4–F12) está en [DESIGN §15](docs/DESIGN.md#15-plan-de-pruebas) y [§21.6](docs/DESIGN.md#216-flujos-de-integración-probados-testscontratosintegrationtests).

### Calidad: formato y git hooks

- **Editor:** al abrir el repo, VS Code recomienda C# Dev Kit, SonarQube for IDE (SonarLint) y EditorConfig
  (`.vscode/extensions.json`); `.vscode/settings.json` formatea al guardar.
- **Formato:** tabs y LF, definidos en `.editorconfig` y `.gitattributes`. `dotnet build` falla con `IDE0055` si
  un `.cs` no cumple; se corrige con `dotnet format Contratos.slnx`.
- **Hooks** (Husky, se instalan con `npm install`; requieren Node ≥ 20):

  | Hook | Hace | Bloquea si… |
  |---|---|---|
  | `pre-commit` | `dotnet format` sobre los `.cs` del stage (lint-staged) y tests de unit y de contrato | un test falla |
  | `commit-msg` | commitlint (Conventional Commits) | el mensaje no es `tipo(alcance): resumen` |
  | `pre-push` | `dotnet build -c Release` y los mismos tests | no compila o un test falla |

### CI y SonarCloud

`.github/workflows/ci.yml` corre en cada push a `main`, `develop` y `feature/**` y en cada PR hacia `main` o `develop`:

1. `dotnet format --verify-no-changes` (el CI también exige los tabs).
2. `dotnet build -c Release`.
3. Tests de Domain y Application (unit y de contrato) y de integración (Testcontainers con el Docker del runner), con
   cobertura de `Contratos.Domain` y `Contratos.Application` (`coverage.runsettings`, formatos cobertura y opencover).
4. Análisis de SonarCloud con la cobertura; si el Quality Gate falla, el CI queda en rojo.
5. Reporte HTML de cobertura como artefacto (`reporte-cobertura`) y resumen en la página de la corrida.

Configuración en GitHub (*Settings → Secrets and variables → Actions*); sin `SONAR_TOKEN` el CI corre igual y salta Sonar:

| Tipo | Nombre | Valor |
|---|---|---|
| Secret | `SONAR_TOKEN` | Token de SonarCloud (*My Account → Security*) |
| Variable | `SONAR_ORGANIZATION` | `nurtricenter-sistema-mod-6` |
| Variable | `SONAR_PROJECT_KEY` | `nurtricenter-sistema-mod-6_ms-contratos-facturacion-mod-6` |

En SonarCloud, el *Automatic Analysis* del proyecto debe estar apagado (*Administration → Analysis Method*).
Cobertura en local:

```bash
dotnet tool restore
dotnet test --filter "FullyQualifiedName!~Contratos.IntegrationTests" --settings coverage.runsettings \
  --collect:"XPlat Code Coverage" --results-directory TestResults
dotnet tool run reportgenerator -reports:"TestResults/**/coverage.cobertura.xml" -targetdir:TestResults/reporte
```

### Demo

La demo de extremo a extremo vive en el repositorio del API Gateway, no en este servicio: la colección
Postman `NUR-TRICENTER-Defensa` y el script `flujo-e2e.ps1` recorren el camino feliz completo (catálogo, contratación de
`CATERING` con vigencia derivada del plan, pago, cancelación y el cobro automático de un control
adicional, HU-24) y los casos negativos, todos a través del API Gateway.
