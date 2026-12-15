# ms-contratos-facturacion — Guía de trabajo

Microservicio **BC3 — Contratos y Facturación** del sistema NUR-TRICENTER (subdominio genérico).
Gestiona el catálogo de servicios, contrata en nombre del paciente, factura y cobra.

| Dato | Valor |
|---|---|
| Puerto | **5030** (API) · PostgreSQL `contratos_db` en el puerto host 5435 |
| Nombre en Consul (H1) | `ms-contratos` (`ServiceDiscovery:ServiceId`), check HTTP sobre `/health` |
| Cola RabbitMQ (M1) | `ms-contratos.eventos` en el exchange `nurtricenter.events`, con su `ms-contratos.eventos.dlq` |
| Entrada pública | El API Gateway, que reenvía su prefijo del servicio quitándolo (S1); el servicio vuelve a validar el JWT (S2) |

## 1. Fuentes de verdad

| Archivo | Qué es | Manda sobre |
|---|---|---|
| Este `CLAUDE.md`, §5 | Las reglas comunes del sistema (G, A, D, M, S, H, K) que aplican aquí | `docs/DESIGN.md` en lo transversal |
| `docs/DESIGN.md` | La especificación del servicio, en 21 secciones: modelo, invariantes (§6), eventos (§9, §21), errores (§13), persistencia (§14), decisiones (§18) y desviaciones (§19) | el código del servicio |
| `.claude/rules/` | Reglas de las capas Domain y Infrastructure | — |
| `INCOHERENCIAS.md` (raíz del repo `nurtricenter-sistema-mod-6`) | Registro global de contradicciones de todos los servicios. **Solo existe desde la primera** (lo crea `/incoherencia`) | — |

- Los contratos campo a campo de los eventos son los del **catálogo de eventos del sistema** (§5 y §5.1);
  `docs/DESIGN.md` §9 y §21 dicen qué hace BC3 con cada uno. Un contrato de integración cambia primero en
  el catálogo, después en el productor y por último en los consumidores (G2).
- **El código es la verdad cuando un documento lo contradice (G3).** Se corrige uno de los dos; nunca quedan distintos.

## 2. Comandos

```
dotnet build
dotnet test                                   # suite completa
dotnet test --filter Capa=Unit                # solo una parte de los unitarios
dotnet test --filter Capa=Integracion         # requiere Docker (Testcontainers)
dotnet run --project src/Contratos.WebApi     # http://localhost:5030/swagger
dotnet ef migrations add <Nombre> --project src/Contratos.Infrastructure --startup-project src/Contratos.WebApi
docker compose up -d --build                  # contratos_db y contratos_api; necesita la red nurtricenter_net
npm install                                   # una vez por clon: instala los git hooks (Husky)
dotnet format Contratos.slnx                  # aplica el .editorconfig (tabs, LF)
dotnet test --settings coverage.runsettings --collect:"XPlat Code Coverage" --results-directory TestResults   # cobertura (Domain + Application)
```

- **Formato:** tabs y LF (`.editorconfig` y `.gitattributes`). `IDE0055` es error y `EnforceCodeStyleInBuild`
  (`Directory.Build.props`) lo aplica en `dotnet build`: una línea indentada con espacios rompe el build.
- **Git hooks (`.husky/`):** `pre-commit` formatea los `.cs` del stage (lint-staged) y corre los tests de
  unit y de contrato (todo menos `Contratos.IntegrationTests`); `commit-msg` valida Conventional Commits
  (commitlint); `pre-push` compila en Release y repite esos tests. No se saltan con `--no-verify`.
- **CI (`.github/workflows/ci.yml`):** en push a `main`, `develop` y `feature/**` y en PR: formato, build Release,
  tests (también integración) con cobertura y SonarCloud (Quality Gate obligatorio si existe el secreto `SONAR_TOKEN`).

La infraestructura común (Consul, RabbitMQ y gateway, red `nurtricenter_net`) la levanta el repositorio del
API Gateway. Las migraciones se aplican al arrancar en Development, o con `Database:MigrarAlArrancar`.

## 3. Estructura y capas

```
src/Contratos.Domain          los cuatro agregados, VOs (Money primero), eventos de dominio, catálogos *Errors
src/Contratos.Application     commands, records de las queries, handlers, políticas, IntegrationEvents/,
                              Integracion/Manejadores/, Saga/, ReadModels/, puertos
src/Contratos.Infrastructure  DbContext, configuraciones, repositorios, PacienteConocidoStore, UnitOfWork,
                              Queries/, Outbox, Inbox, RabbitMQ, proceso programado (Tareas/)
src/Contratos.WebApi          controllers, Program.cs, middleware de errores, /health, registro en Consul
                              (ServiceRegistration + MantenedorDeRegistro, R-1)
tests/Contratos.Domain.Tests       un test por invariante de dominio
tests/Contratos.Application.Tests  orquestación, idempotencia, saga y contratos de eventos (EventosJson/)
tests/Contratos.IntegrationTests   flujos F4–F12 contra PostgreSQL real (Testcontainers), secreto JWT y registro en Consul
```

- **Regla de dependencias (A1, A2):** WebApi → Application e Infrastructure; Infrastructure → Application → Domain.
  `Domain` referencia únicamente `Joseco.DDD.Core`: nada de EF Core, HTTP, `System.Text.Json` ni MediatR,
  salvo los `record : DomainEvent`. Application no usa EF Core.
- Los **handlers de query viven en `Infrastructure/Queries/`** y el record de la query en Application.
  Las consultas comparan el id tipado completo, nunca `.Value`, y las lecturas van con `AsNoTracking()`.
- Un caso de uso, una carpeta, con su Command y su Handler.

## 4. Stack y trampas de Joseco.DDD.Core

- .NET 10 (C# 13), EF Core 10, PostgreSQL 16, xUnit, Swashbuckle, `Joseco.DDD.Core` 1.0.2.
- **MediatR pineado en 12.5.0**: desde la 13 exige licencia y avisa en cada build (`docs/DESIGN.md` §18). No se sube.
- No existe `Error.Validation(...)`: se usa `new Error(codigo, mensaje, ErrorType.X, args)`.
- Los agregados lanzan `DomainException(Error)` con el código del catálogo de `docs/DESIGN.md` §13 y su
  `ErrorType` exacto; no devuelven `Result`. Desde Domain solo salen `Validation` y `Conflict`. **Nunca se
  copia el `ErrorType` de un código parecido.**
- `Entity(Guid.Empty)` lanza `ArgumentException`: **ningún `Guid` externo entra al constructor de un
  agregado**; el id se genera con `Guid.NewGuid()` en el factory (`docs/DESIGN.md` §13.5).
- `DomainEvent.OccuredOn` (una sola `r`) usa `DateTime.Now`, por eso **ningún evento de integración lo lee**:
  sus fechas salen del `TimeProvider` inyectado (D7). `DateTime.UtcNow` solo en metadatos de infraestructura
  (`ocurrido_en` del outbox, `recibido_en` del inbox).
- `IRepository<T>` solo tiene `GetByIdAsync` y `AddAsync`. Lo demás va en `IContratoRepository`,
  `IFacturaRepository`, `IControlAdicionalRepository` e `IServicioCatalogoRepository`, declaradas en Application (`docs/DESIGN.md` §14.5).
- `builder.Ignore(x => x.DomainEvents)` en cada agregado, y colecciones privadas mapeadas por string (`"_lineas"`).
- `UnitOfWork.CommitAsync` publica los eventos de dominio por MediatR **antes** de `SaveChanges`: las
  políticas escriben el outbox en la misma transacción.

## 5. Reglas comunes del sistema

Son las mismas en los seis microservicios y el gateway. **DEBE** salvo que se indique.

**Gobierno (G).** G1: una sola fuente de verdad para lo transversal (estas reglas y el catálogo de eventos).
G2: un contrato de integración cambia en el orden catálogo → productor → consumidores. G3: el código es la verdad.

**Arquitectura (A).**
- A1: dependencias hacia adentro; Domain no importa ORM, web, broker ni serialización. A2: Application sin ORM.
- A3: eventos de dominio e integración separados; la traducción ocurre en el borde (políticas de Application).
- A4: **no hay HTTP síncrono entre servicios** en tiempo de ejecución; todo llega por RabbitMQ.
- A5: **todo éxito es 200 con cuerpo JSON** (nunca 201 ni 204). Una creación o un comando devuelven el
  recurso como lo devuelve su GET. JSON en camelCase, también los errores y `/health`.

**DDD (D).**
- D1: modelo rico; ningún setter público; las invariantes se comprueban en el agregado antes de mutar,
  citando su código (`// C11 (RN-25)`).
- D2: todo fallo de negocio esperable es **400 o 409, nunca 500**. Id mal formado o vacío: 400 `ID_INVALIDO`
  (sin restricciones `:guid` en las rutas). Id bien formado que no existe: 400 `<ENTIDAD>_NO_ENCONTRADO`
  (`ErrorType.NotFound` ⇒ 400); si es la réplica de otro BC que puede no haber llegado, el código de la
  invariante (`C1_PACIENTE_DESCONOCIDO`). 404 solo para un path inexistente. Denegación por rol o pertenencia:
  403 `ACCESO_DENEGADO`. Un código, un caso, con mensaje en español con tilde. No se usa 422.
  **Nunca `Parse`, siempre `TryParse`** con la petición, el payload de un evento y la configuración; excepciones:
  la configuración de arranque puede fallar rápido, y las conversiones de EF (`HasConversion`) de valores que
  escribió el propio servicio pueden usar `Parse`.
- D2.1: catálogo genérico, idéntico en todo el sistema, nunca con el texto de una excepción:

  | Caso | HTTP | `codigo` |
  |---|---|---|
  | Bug real | 500 | `ERROR_INTERNO` |
  | Base o broker inalcanzable | 503 | `SERVICIO_NO_DISPONIBLE` |
  | Restricción única o FK sin índice de negocio / concurrencia optimista | 409 | `CONFLICTO_DE_DATOS` / `CONFLICTO_DE_CONCURRENCIA` |
  | Cuerpo ilegible o campo con tipo incorrecto (binding) | 400 | `SOLICITUD_INVALIDA` |
  | Valor que rechaza un VO o el dominio (`ArgumentException`) | 400 | `VALOR_INVALIDO` |
  | Id mal formado o vacío | 400 | `ID_INVALIDO` |
  | Longitud o rango excedido en la base | 400 | `DATO_FUERA_DE_RANGO` |
  | Cuerpo demasiado grande / Content-Type no soportado | 413 / 415 | `SOLICITUD_DEMASIADO_GRANDE` / `TIPO_DE_CONTENIDO_NO_SOPORTADO` |
  | Path inexistente / método no permitido | 404 / 405 | `RECURSO_NO_ENCONTRADO` / `METODO_NO_PERMITIDO` |
  | Sin token / rol insuficiente o recurso ajeno | 401 / 403 | `NO_AUTENTICADO` / `ACCESO_DENEGADO` |

  Los mensajes exactos están en `src/Contratos.WebApi/Middleware/ErroresGenericos.cs` y `docs/DESIGN.md` §13.4.
  Un error de negocio usa su código propio de `docs/DESIGN.md` §13, nunca uno de esta tabla.
- D3: un agregado por transacción; lo que toca a otro viaja por evento. D4: cada regla del caso vive en su BC
  dueño (aquí: facturación al contratar, controles cobrados sin catering y la duración 15/30 del contrato de catering).
- D5: todo cambio de estado que otro BC necesita conocer emite un evento. D6: nunca se inventa un dato faltante
  (`Guid.Empty`, valores por defecto): es un estado del modelo o un error.
- D7: el «hoy» del negocio se calcula en `America/La_Paz` con un reloj inyectable (`TimeProvider`,
  `ZonaNegocio.Hoy`), nunca con `DateTime.Now` ni `DateTime.UtcNow` en Domain o Application.
- D8: todo lo que se crea o modifica guarda `fecha_creacion` y `fecha_modificacion` como instante
  (`timestamptz`); las fija la capa de persistencia (nunca el handler) y se devuelven en UTC-4 con `-04:00`.

**Mensajería (M).**
- M1: exchange topic durable `nurtricenter.events`; routing keys `<entidad>.<participio>` en snake_case; una
  cola `<servicio>.eventos`. M2: DLX `nurtricenter.events.dlx` con una cola `<cola>.dlq`.
- M3: un fallo transitorio (incluida una carrera de concurrencia, `DbUpdateConcurrencyException`) se reintenta una vez y después va a la DLQ; un payload que viola el contrato
  (ilegible o sin un id obligatorio) o que rechaza una regla de negocio (`DomainException`) va directo a la DLQ.
- M4: el **Outbox** se escribe en la misma transacción que el agregado; un relay publica con publisher
  confirms y `message_id` es el Id de la fila de outbox. El relay toma las filas con bloqueo de fila que salta
  las bloqueadas (cada fila la publica una sola réplica) y aparta una fila (`fallido_en`) tras 10 intentos
  fallidos con el broker disponible; una caída del broker no cuenta intentos.
- M5: el **Inbox** (`message_id` + consumidor) se guarda en la misma transacción que el efecto. M6: los
  manejadores además son idempotentes.
- M7: Ids UUID en texto, fechas de negocio `YYYY-MM-DD`, importes decimales como texto (excepción: `monto` de
  `factura.emitida` viaja como número); los instantes de auditoría (`fechaConfirmacion`, `fechaAnulacion`) viajan como
  timestamp ISO 8601. Cada evento conserva el estilo de su productor (.NET camelCase, Python snake_case) y los
  consumidores toleran los dos.
- M8: todo evento publicado tiene un consumidor con efecto o está marcado como informativo en el catálogo.

**Seguridad (S).**
- S1: el gateway es la única entrada pública. S2: cada servicio valida el JWT por su cuenta, con la
  autenticación activada por defecto. S3: cada endpoint declara sus roles (la misma matriz de roles que aplica el gateway).
- S4: con rol `paciente`, el recurso debe ser del paciente del claim `paciente_id` (lo emite el gateway; sin él, 403).
- S6: `JWT_SECRET`, `JWT_ISSUER` y `JWT_AUDIENCE` son las mismas variables en todo el sistema, con el secreto sin valor por defecto: los secretos salen del `.env` (no versionado; `.env.example` con marcadores) junto con las credenciales de RabbitMQ y de la base, y el servicio o el compose no arrancan si falta uno (R-8). `JWT_ISSUER` y `JWT_AUDIENCE` **no son secretos**: tienen valor por defecto (`nurtricenter-gateway`, `nurtricenter-api`) en el compose y en la configuración, deben ser iguales en el gateway y en los seis servicios y el `.env` puede sobrescribirlos. Solo `appsettings.Development.json` y los tests (`ContratosWebApplicationFactory.SecretoJwt`) llevan un secreto. Las credenciales de RabbitMQ tampoco tienen valor por defecto: con `RabbitMq:Habilitado=true`, sin `RabbitMq:UserName`/`Password` el servicio no arranca (`CredencialesRabbitMqTests`); `guest`/`guest` solo en `appsettings.Development.json`.
- S8: `FallbackPolicy` autenticada; solo `/health` es anónimo. Un token con más de un `rol` no tiene ninguno (403).

**Descubrimiento y salud (H).** H1: registro en Consul con el nombre que usa el gateway y un check HTTP sobre `/health`; cada instancia lo comprueba periódicamente y lo rehace si Consul lo perdió (R-1). H2: `/health`
comprueba la base y el broker y responde 200 o 503 con el formato único
`{"estado":"DISPONIBLE"|"NO_DISPONIBLE","componentes":[{"nombre":"baseDeDatos",...},{"nombre":"broker",...}]}`.
H3 (**DEBERÍA**): `X-Correlation-Id` de punta a punta. Se acepta si cumple `^[A-Za-z0-9._-]{1,64}$`; si falta o
no cumple se genera uno (nunca se rechaza) y toda respuesta lo devuelve, también los errores. Cada fila de outbox
guarda `correlation_id` (el del contexto; sin contexto, uno nuevo) y el relay lo publica como propiedad AMQP
`correlation_id` (una fila anterior sin valor sale con su `message_id`). El consumidor toma el `correlation_id` del
mensaje (si falta, su `message_id`) como contexto del manejador, así los eventos que emite lo heredan; un job que
escribe en el outbox abre un id nuevo por ejecución, y los logs de la petición y del mensaje lo incluyen
(`docs/DESIGN.md` §21.7).

**Clean Code y tests (K).**
- K1: lenguaje ubicuo del caso (Paciente, Contrato, Factura, Plan...). K2: ninguna constante de negocio fija en
  un handler (la tasa de impuesto vive en `FacturacionOptions`). K3: un único handler por acción y ninguna dependencia muerta sin documentar su motivo.
- K4: un test unitario por invariante, un test de contrato por evento publicado o consumido, y Outbox e Inbox
  con al menos un test de integración. Tests AAA, un comportamiento por test, fechas fijas, aserciones con
  `Assert` de xUnit (nunca FluentAssertions); la integración corre contra una base real, nunca en memoria.

## 6. Reglas propias de BC3

**El dinero siempre es `Money`, nunca un `decimal` suelto.** BC3 es el único servicio que maneja montos.
`Money` rechaza montos negativos y monedas fuera de la lista cerrada `{ BOB, USD }` (exacta y en mayúsculas:
`"EUR"` se rechaza en el VO). El `decimal` solo aparece en los DTO y en los eventos (`monto` + `moneda`).
**Todo VO de varios campos expone `Clonar()` y se clona al cambiar de dueño** (`ServicioCatalogo.PrecioVigente`
→ `Servicio.Precio` → `LineaFactura.PrecioUnitario`): compartir la instancia deja columnas en `null`.

**Cuatro agregados:** `ServicioCatalogo`, `Contrato`, `Factura` y `ControlAdicional`. `LineaFactura` es la
entidad hija de `Factura` y la única colección. `PacienteConocido` es un **read model**, no un agregado:
`IPacienteConocidoStore`, con su propio `SaveChangesAsync` fuera del `UnitOfWork` (`docs/DESIGN.md` §5.7). `Factura`
es agregado propio porque nace de dos orígenes y uno, el control adicional, no tiene contrato (`docs/DESIGN.md` §5.2).

**Diez invariantes viven fuera del agregado** (`docs/DESIGN.md` §6.1), y sus `Error` igual llevan el prefijo `C`:

| Código | Vive en | Por qué |
|---|---|---|
| C1, C2, C9 | `ContratarServicioCommandHandler` | Dependen de la réplica `PacienteConocido` o del catálogo |
| C3 | Ídem + índice único filtrado | Regla sobre el conjunto de contratos del paciente |
| C5 | Ídem, `ConfirmarContratoCateringCommandHandler` + `UnitOfWork` | Dos agregados en un commit; el catering se factura al confirmarse |
| C7, C10 | `ProcesarEvaluacionRegistradaCommandHandler` | Cruzan `ControlAdicional`, `Contrato` y el catálogo |
| C8 | `CancelarContratoCommandHandler` | Cruza `Contrato` y `Factura` |
| C13 (monto exacto) | `RegistrarPagoCommandHandler` | El total está en `Factura`, el pago en `Contrato` |
| C16 | `PublicarServicioContratadoHandler` | El agregado no accede a réplicas de otros contextos |

**C11: los tres importes se calculan, nunca se reciben.** `Factura.Emitir` recibe líneas y un porcentaje
(`0 ≤ pct ≤ 100`); el impuesto se redondea una sola vez sobre el subtotal (`MidpointRounding.AwayFromZero`).
La tasa vive en `FacturacionOptions` (13 por defecto), nunca en Domain.

**C17 y C4: la vigencia se deriva.** `FechaFin = FechaInicio + DuracionDias − 1`, y `EstaVigenteEn` incluye
ambos bordes. Para `CATERING` las fechas salen de `PacienteConocido` (RN-01b): la `FechaInicio` del comando se
ignora en silencio, y la regla 15/30 (C4) la comprueba `Contrato.ContratarCatering`. `COMPLETADO` se deriva para
leer (`EstadoDerivado(hoy)`) y lo materializa el job `TareasProgramadas` una vez por día de La Paz, que publica
`contrato.completado`; el cierre al recontratar queda como red de seguridad del índice de C3.

**Saga de contratación de catering (C23, catálogo de eventos §5.1, `docs/DESIGN.md` §21.4).** El catering nace
`PENDIENTE_CONFIRMACION` y sin factura. `calendario.creado` lo confirma (factura + `ACTIVO` en un commit,
`contrato.confirmado`); `calendario.rechazado` o el TIMEOUT de 10 minutos lo anulan (`contrato.anulado`). Las
respuestas son idempotentes y la carrera con el TIMEOUT la resuelve `xmin`. EVALUACION y ASESORAMIENTO no pasan por la saga.

**RN-06 es una lectura binaria.** Con catering vigente en la fecha nunca se cobra un control. No cobrar es
200 sin efecto, no un error, y C10 se comprueba antes que cualquier otra condición del handler.

## 7. Cómo trabajamos

- **Plan antes de código.** Todo cambio que no sea trivial se propone como plan concreto (qué regla, qué
  archivos, qué tests) y se espera la aprobación del usuario antes de escribir.
- **Test primero.** Para cada regla: test en rojo observado (RED), implementación, test en verde (GREEN).
  Un test nunca se hace pasar tocando `src/` a ciegas: si revela que el código contradice la especificación,
  se aplica el protocolo de incoherencias.
- **La documentación se actualiza con el código**, en el mismo cambio: `docs/DESIGN.md`, este `CLAUDE.md` y
  `.claude/rules/` cuando el cambio los toca.
- **Al cerrar un bloque:** `dotnet build` y `dotnet test`. Se informa el resultado real, incluido lo que no se
  pudo probar (por ejemplo, la integración sin Docker).
- **Commits:** solo cuando el usuario lo pide (`settings.json` además pide confirmación). Conventional Commits en
  español, en imperativo y sin punto final, sin atribución de IA:
  `feat(dominio): agregar invariante C11 de cálculo de factura`. Tipos: feat · fix · test · refactor · docs · chore.
- **Nunca** `git push`, `git reset --hard`, `dotnet ef migrations remove`, `database drop` ni borrados de datos
  (los bloquean los permisos y el hook `bloquear-destructivos`).

## 8. Protocolo de incoherencias — parada obligatoria

Si dos fuentes se contradicen (este `CLAUDE.md`, `docs/DESIGN.md`, el catálogo de eventos o el código):

1. No la resuelvas por tu cuenta ni elijas la opción que te parezca mejor.
2. No escribas código que dependa del punto en disputa. Si podés avanzar con otra parte, seguí y dejalo aislado.
3. Registrala con `/incoherencia <descripción>`: agrega la entrada `INC-<n>` con estado `ABIERTA` en
   el `INCOHERENCIAS.md` global del repositorio de sistema `nurtricenter-sistema-mod-6` (clonado al lado de este: `../nurtricenter-sistema-mod-6/INCOHERENCIAS.md`), y crea el archivo con su plantilla si es la primera.
4. Empezá la respuesta con `⚠ INC-<n>`, con las opciones y tu recomendación.
5. Solo el usuario decide. Cuando decida, se anota su decisión en la entrada y pasa a `RESUELTA`.

`/verificar-coherencia` audita el repositorio (grep determinista más el agente `auditor-coherencia`) y solo
registra las candidatas que el usuario confirma.

## 9. Configuración de Claude (`.claude/`)

| Mecanismo | Cuándo | Qué hace |
|---|---|---|
| `hooks/incoherencias-abiertas.ps1` | `SessionStart` | Lista las entradas `ABIERTA` de `INCOHERENCIAS.md`, si existe |
| `hooks/bloquear-destructivos.ps1` | Antes de Bash/PowerShell | Bloquea comandos irreversibles |
| `hooks/guardian-capas.ps1` | Antes de Edit/Write | Bloquea dependencias prohibidas en Domain (A1) |
| `hooks/chequeos-reglas.ps1` | Después de Edit/Write | Avisa, sin bloquear, de violaciones fáciles de reconocer: reloj real en Domain/Application (D7), `Parse` (D2), 201/204/422 (A5). Con `-Todos` revisa el repositorio entero |
| `hooks/cierre-de-turno.ps1` | `Stop` | Formatea, compila, corre los tests y recuerda las incoherencias abiertas |
| Skills | Cuando se piden | `/incoherencia`, `/verificar-coherencia`, `/defensa` |
| `.husky/` (git, no Claude) | `pre-commit`, `commit-msg`, `pre-push` | Formato y tests antes del commit, Conventional Commits, build Release antes del push (§2) |
| Agentes | Cuando se piden | `auditor-coherencia`, `auditor-contratos`, `revisor-ddd`, `verificador-invariantes` (solo lectura) |
