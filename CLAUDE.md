# ms-contratos-facturacion — Guía de trabajo

Microservicio del sistema NUR-TRICENTER. BC3 — Contratos y Facturación.
Subdominio genérico. La especificación de este servicio es `docs/DESIGN.md`; lo transversal lo fija la raíz
(`../../CLAUDE.md`, `../../REGLAS-MINIMAS.md`).

## Jerarquía documental

**Antes que esta guía rige `../../CLAUDE.md`** (la guía común del repositorio) junto con
`../../REGLAS-MINIMAS.md` y el catálogo de eventos de `../../ESTADO-IMPLEMENTACION.md` §5.
Esta guía describe solo el interior de este microservicio y no puede contradecirlas (G1).

| Archivo | Qué es |
|---|---|
| `docs/DESIGN.md` | La especificación de este microservicio. §21 describe la fase del Módulo 5 (broker, Outbox, Gateway, Consul, JWT) |
| `../../INCOHERENCIAS.md` | El registro único de contradicciones de todo el repositorio |
| `../../odd/tasks/plan-adecuacion.md` | El plan vivo: specs, partes y log de decisiones |

`DESIGN.md` manda sobre el código de este servicio. Si el código lo contradice, es una
incoherencia: se corrige uno de los dos, nunca quedan distintos (G3).

## Protocolo de incoherencias — PARADA OBLIGATORIA

Si detectas una contradicción entre la raíz (`REGLAS-MINIMAS.md`, el catálogo), `docs/DESIGN.md`
y/o el código:

1. NO la resuelvas por tu cuenta. NO elijas la opción que te parezca mejor.
2. NO sigas escribiendo código que dependa del punto en disputa.
3. Añade una entrada a `../../INCOHERENCIAS.md` con el formato de su plantilla, el siguiente
   `INC-<n>` y el estado ABIERTA.
4. Dímelo en la respuesta, en la primera línea, empezando por `⚠ INC-<n>`.
5. Si puedes seguir con otra parte que no dependa de eso, sigue y déjalo
   aislado. Si no, para y espera.

Solo el usuario decide una incoherencia. Cuando lo haga, se anota su decisión en la entrada.

## Reglas no negociables

- **Modelo rico.** Ningún setter público en el dominio. Nada de clases con solo
  propiedades y la lógica en el handler: eso es el modelo anémico y es lo que
  la Actividad 3 penaliza.
- **Las invariantes viven donde dice §6 de docs/DESIGN.md**, que para cada una
  indica si es del agregado, del VO, de la entidad hija o del handler. No se
  mueven de sitio. Cada comprobación cita su código: `// C11 (RN-25)`.
- **Los códigos no se inventan ni se renumeran.** RN-xx y HU-xx salen del caso de estudio (`../../CASO-DE-ESTUDIO.md`) y de
  docs/DESIGN.md §4; C1–C23 de docs/DESIGN.md §6. Si falta uno, es una incoherencia.
- **Regla de dependencias:** Domain ← Application ← Infrastructure ← WebApi.
  `Domain` referencia únicamente `Joseco.DDD.Core`; nada de EF Core, HTTP ni
  MediatR, salvo los `record : DomainEvent`.
- **Errores.** Los agregados lanzan `DomainException(Error)` con un `Error` del
  catálogo de docs/DESIGN.md §13 y el `ErrorType` exacto que ahí se declara
  (§13). Nunca excepciones nativas de .NET desde Domain, nunca un
  código inventado, y **nunca se copia el ErrorType de un código parecido**.
  Desde `Domain` solo salen `Validation` y `Conflict`.
- **Nunca `Parse`, siempre `TryParse`** (`docs/DESIGN.md` §13). Ninguna
  conversión de texto a enum, número, `Guid` o fecha —binding de un DTO,
  mapeo de un evento entrante, lectura de configuración— puede lanzar una
  excepción nativa. `Enum.Parse<T>(...)` sin guarda devuelve **500** donde
  debía devolver 400. La conversión fallida lanza `DomainException` con
  código de catálogo.
- **Colecciones**: campo privado `_lineas` + `IReadOnlyCollection<T>` público.
- **Idempotencia** en los tres endpoints de integración entrante.
- Un caso de uso, una carpeta, con su Command y su Handler.

## Joseco.DDD.Core

Las trampas de la API real del paquete (resumen; la guía común repite lo esencial en
`../../CLAUDE.md` §6):

- NO existe `Error.Validation(...)`. Se usa el constructor:
  `new Error(codigo, mensaje, ErrorType.Validation, args)`.
- `DomainEvent.OccuredOn` va con una sola `r` y usa `DateTime.Now` (hora
  local). **Ningún evento de integración lo lee**: sus fechas de negocio salen del
  `TimeProvider` inyectado en UTC-4 (S21) y solo las marcas técnicas del outbox usan
  `DateTime.UtcNow` (`docs/DESIGN.md` §9.3).
- `Entity(Guid.Empty)` lanza `ArgumentException`, no `DomainException`. Por eso
  **ningún `Guid` externo llega al constructor de un agregado**: se genera con
  `Guid.NewGuid()` dentro del factory (`docs/DESIGN.md` §13.5).
- `IRepository<T>` solo tiene `GetByIdAsync` y `AddAsync`. Lo demás va en
  `IContratoRepository`, `IFacturaRepository`, `IControlAdicionalRepository` e
  `IServicioCatalogoRepository`, declaradas en **Application** (§14.5 — CON-INC-1, resuelta con la opción B).
- `builder.Ignore(x => x.DomainEvents)` en la configuración de cada agregado.
- Los agregados lanzan, no devuelven `Result`. No mezcles los dos estilos.

## Reglas propias de BC3

**El dinero SIEMPRE es `Money`, nunca un `decimal` suelto.** Es la regla central:
BC3 es el único microservicio que maneja montos (catálogo de eventos, `../../ESTADO-IMPLEMENTACION.md` §5) y ningún método
del dominio recibe ni devuelve un `decimal` de dinero. `Money` valida al
construirse que el monto no sea negativo y que la moneda esté en la **lista
cerrada `{ BOB, USD }`**, exacta y en mayúsculas: `"EUR"` se rechaza en el VO, no
en el handler. El `decimal` solo aparece en los DTO de la API y en los contratos
de evento (catálogo de eventos, `../../ESTADO-IMPLEMENTACION.md` §5: `monto` + `moneda`). Y **todo VO de varios campos
expone `Clonar()` y se clona al cambiar de dueño**: el precio recorre
`ServicioCatalogo.PrecioVigente` → `Servicio.Precio` → `LineaFactura.PrecioUnitario`,
y compartir la instancia deja columnas en `null` sin que ningún test lo note.

**Cuatro agregados, y son cuatro:** `ServicioCatalogo`, `Contrato`, `Factura` y
`ControlAdicional`. `LineaFactura` es entidad hija de `Factura` y la única
colección. `PacienteConocido` es un **read model, no un agregado**:
`IPacienteConocidoStore`, con su propio `SaveChangesAsync` fuera del `UnitOfWork`
(§5.7). `Factura` es agregado propio porque nace de dos orígenes y uno —el
control adicional— **no tiene contrato** (§5.2). Es materia de defensa.

**Diez invariantes NO viven en el agregado**, y no es un olvido (§6.1). C4 (15/30 días)
se movió al agregado en el plan de adecuación (S16) y ya no está en esta tabla:

| Código | Vive en | Por qué |
|---|---|---|
| C1, C2, C9 | `ContratarServicioCommandHandler` | Dependen de la réplica `PacienteConocido` o del catálogo; el agregado no ve ninguno de los dos |
| C3 | Ídem + índice único filtrado en base de datos | Es una regla sobre el conjunto de contratos del paciente |
| C5 | Ídem y `ConfirmarContratoCateringCommandHandler` + `UnitOfWork` | Es una regla sobre dos agregados a la vez; el catering se factura al confirmarse (S22) |
| C7, C10 | `ProcesarEvaluacionRegistradaCommandHandler` | Cruzan `ControlAdicional`, `Contrato` y el catálogo |
| C8 | `CancelarContratoCommandHandler` | Cruza `Contrato` y `Factura` |
| C13 (monto exacto) | `RegistrarPagoCommandHandler` | El total está en `Factura`, el pago en `Contrato` |
| C16 | `PublicarServicioContratadoHandler` | El agregado no accede a réplicas de otros contextos |

Sus objetos `Error` **sí** se catalogan con el prefijo `C` (`docs/DESIGN.md` §13):
el vocabulario del error es vocabulario de dominio aunque lo lance Application.

**C11: los tres importes se calculan, nunca se reciben.** `Factura.Emitir` recibe
**líneas y un porcentaje** (`0 ≤ pct ≤ 100`). El impuesto se redondea una sola vez
sobre el subtotal ya sumado (`MidpointRounding.AwayFromZero`) para que
`subtotal + impuesto = total` al céntimo. La tasa vive en `FacturacionOptions`,
13 por defecto, nunca en Domain.

**C17 y C4: la vigencia no se elige, se deriva.** `FechaFin = FechaInicio +
DuracionDias − 1` —15 días desde el 1 terminan el 15— y `EstaVigenteEn` es
verdadero en **ambos** bordes. Para `CATERING` las fechas salen de
`PacienteConocido` (RN-01b): el comando no las acepta y la `FechaInicio` opcional
se **ignora en silencio**. La regla 15/30 (C4) la comprueba `Contrato.ContratarCatering`.
`COMPLETADO` se **deriva** para leer —`EstadoDerivado(hoy)`, nunca la columna— y lo
materializa el job `TareasProgramadas` una vez por día de La Paz (S16), que publica
`contrato.completado`; el cierre al recontratar queda como red de seguridad del índice
único filtrado de C3. «Hoy» siempre es `ZonaNegocio.Hoy(TimeProvider)` (S21), nunca
`DateTime.Now` ni `DateTime.UtcNow`.

**Saga de catering (S22, C23).** El catering nace `PENDIENTE_CONFIRMACION` y sin factura.
`calendario.creado` lo confirma (factura + `ACTIVO` en un commit, `contrato.confirmado`);
`calendario.rechazado` o el TIMEOUT de 10 min lo anulan (`contrato.anulado`). Las
respuestas son idempotentes y la carrera con el TIMEOUT la resuelve `xmin`. EVALUACION
y ASESORAMIENTO no pasan por la saga. Ver `docs/DESIGN.md` §21.4.

**RN-06 es una lectura binaria, no un contador.** Con catering vigente en la fecha
nunca se cobra un control, y una `QUINCENAL` no genera cobro jamás. No cobrar es
**200 sin efecto, no un error**, y C10 se comprueba **antes que cualquier otra
condición** del handler.

## Cómo trabajamos

- Fases en orden. Ninguna empieza si la anterior no compila y no pasa tests.
- El trabajo actual sigue el plan de adecuación (`../../odd/tasks/plan-adecuacion.md`): cada
  tarea cita su spec y registra RED/GREEN en el Log.
- Antes de escribir código de una fase, propón el plan y espera aprobación.
- Al terminar un bloque: `dotnet build` y `dotnet test`.
- No ejecutes `git commit` ni `git push`. Prepara el mensaje y para.
- No ejecutes nada que borre datos o migraciones.

## Stack

- .NET 10 (`net10.0`) · C# 13
- `Joseco.DDD.Core` 1.0.2
- MediatR **12.5.0** (CQRS) — versión pineada, no la subas: 13+ exige
  licencia y avisa en cada build (`docs/DESIGN.md` §18)
- EF Core 10 · PostgreSQL 16 · xUnit · Swashbuckle

## Estructura

```
src/Contratos.Domain          los cuatro agregados, VOs (Money primero),
                              eventos de dominio, catálogos *Errors
src/Contratos.Application     commands, queries (records), handlers, políticas,
                              IntegrationEvents/, ReadModels/, puertos
src/Contratos.Infrastructure  DbContext, configuraciones, repositorios,
                              PacienteConocidoStore, UnitOfWork, Queries/,
                              publicador de eventos
src/Contratos.WebApi          controllers, Program.cs, middleware de excepciones
tests/Contratos.Domain.Tests       un test por invariante de dominio
tests/Contratos.Application.Tests  orquestación, idempotencia y contratos
tests/Contratos.IntegrationTests   flujos F4–F8 contra PostgreSQL real (Testcontainers)
```

## Comandos

```
dotnet build
dotnet test
dotnet test --filter Capa=Integracion         # requiere Docker
dotnet run --project src/Contratos.WebApi     # http://localhost:5030/swagger
dotnet ef migrations add <Nombre> --project src/Contratos.Infrastructure --startup-project src/Contratos.WebApi
dotnet format
```

`docker compose up -d` levanta `contratos_db` (PostgreSQL, base `contratos_db`, puerto host
5435) y `contratos_api`. La API escucha en **5030**.

## Commits

Conventional commits en español, imperativo, sin punto final.
`feat(dominio): agregar invariante C11 de calculo de factura`
Tipos: feat · fix · test · refactor · docs · chore
