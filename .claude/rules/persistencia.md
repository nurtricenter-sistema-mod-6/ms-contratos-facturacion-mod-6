---
description: Reglas de EF Core, mapeo y migraciones para la capa Infrastructure
paths:
  - "src/*.Infrastructure/**/*.cs"
---

# Reglas de persistencia

Este proyecto usa **mapeo directo del dominio con EF Core** (`docs/DESIGN.md` §14): un solo
`DbContext`, sin modelo de persistencia paralelo. El esquema exacto está en
`docs/DESIGN.md` §14.

## Mapeo
- Un `IEntityTypeConfiguration<T>` por agregado, entidad hija y read model en `Persistence/Configurations/`
  (`ContratoConfig`, `FacturaConfig`, `LineaFacturaConfig`, …), y `MensajeriaConfig` para outbox e inbox.
- IDs tipados con `HasConversion`.
- Value objects: `OwnsOne` (`Money` siempre a dos columnas `*_monto` y `*_moneda`), o `HasConversion` si es de
  un solo campo. `Contrato.Pago` es un `OwnsOne` opcional: todas sus columnas en `null` = sin pago.
- Colecciones privadas: `builder.HasMany(typeof(LineaFactura), "_lineas")` — nunca
  `HasMany(x => x.Lineas)`, que exigiría un setter público — **y además**
  `builder.Ignore(f => f.Lineas)` sobre la propiedad pública. Sin ese `Ignore`, EF
  descubre `Lineas` por convención, le asigna `_lineas` como backing field y choca con
  la navegación por string: el modelo falla en tiempo de diseño (`docs/DESIGN.md` §14.4).
- `builder.Ignore(x => x.DomainEvents);` en **todos** los agregados, e `Ignore` del `Id` heredado de `Entity`:
  la clave es el id tipado (`ServicioId`, `ContratoId`, …) mapeado a la columna `id`.
- `ValueGeneratedNever()` en **toda** clave primaria `Guid` generada por el cliente
  (`docs/DESIGN.md` §14.4), incluida `factura_lineas`. Sin esto, una entidad hija nueva puede marcarse
  `Modified` en vez de `Added` y lanzar `DbUpdateConcurrencyException`.
- Nombres de tabla y columna en `snake_case`, en minúsculas.
- Aquí no hay estructuras anidadas ni columnas `jsonb` (anidamiento máximo de dos niveles, `docs/DESIGN.md`
  §14.4). Si apareciera una: `OwnsMany(...).ToJson()` con `HasJsonPropertyName(...)`, **nunca**
  `HasColumnName(...)` dentro del JSON.
- Concurrencia: `Contrato` usa `xmin` como token (`builder.Property<uint>("Version").IsRowVersion()`), que
  resuelve la carrera entre la saga y el TIMEOUT (`docs/DESIGN.md` §7.1).
- Auditoría (D8): `fecha_creacion` y `fecha_modificacion` las fija `Auditoria.Aplicar` dentro de
  `ContratosDbContext.SaveChanges` con el `TimeProvider`; nunca el handler. Un cambio en un owned type cuenta
  como modificación del dueño (`docs/DESIGN.md` §14.2).

## Consultas LINQ con IDs tipados
- Se compara **el id tipado completo**, nunca su `.Value`: `entidad.Id == TipoId.From(guid)`.
  `entidad.Id.Value == guid` lanza `InvalidOperationException` en ejecución y **no lo
  detectan ni el compilador ni los tests con repositorios fake** (`docs/DESIGN.md` §14.4).
- Lectura siempre `AsNoTracking()`.
- Los handlers de query viven aquí, en `Infrastructure/Queries/`; el `record` de la query
  vive en `Application` (`docs/DESIGN.md` §10). Es la única excepción consciente al reparto
  de capas, y obliga a que MediatR escanee también este assembly.

## Índices
- Los que declara `docs/DESIGN.md` §14.3, con `IsUnique()` donde diga: `ux_contratos_catering_activo_por_paciente`
  (C3), `ux_controles_evaluacion_id` (C10) y `ux_servicios_catalogo_tipo_activo` (C15) son únicos y filtrados.
- Un índice único filtrado es el **respaldo físico** de una invariante de unicidad. Si la
  invariante existe y el índice no, solo vive en memoria y dos peticiones concurrentes la
  saltan (`docs/DESIGN.md` §14.3).

## Migraciones
- Una migración por cambio de esquema, con nombre descriptivo (lista en `docs/DESIGN.md` §14.6).
- **Después de generar, se abre el archivo y se lee.** No se aplica a ciegas: la migración
  es el contrato con la base de datos y es lo más caro de revertir.
- Se aplican **automáticamente al arrancar** en Development o con `Database:MigrarAlArrancar=true` (Docker),
  resolviendo el `DbContext` desde un scope antes del pipeline HTTP (`docs/DESIGN.md` §14.4).
- Nunca `dotnet ef migrations remove` ni `database drop`: denegados por permiso y por hook.

## UnitOfWork
- `CommitAsync` recorre el `ChangeTracker`, recoge los `DomainEvents`, **los limpia**, los
  publica por MediatR y **luego** hace `SaveChangesAsync` (`docs/DESIGN.md` §14.6). El orden
  importa: las filas que las políticas escriben en `outbox_messages` entran en el mismo `SaveChanges` (M4).
- Una política que necesite datos **ya persistidos** no funciona con este orden. La solución
  no es reordenar el commit.
- `PacienteConocidoStore` (read model) guarda con su propio `SaveChangesAsync`, fuera del `UnitOfWork`; el inbox
  lo envuelve en la misma transacción que la fila de `eventos_procesados` (M5).

## Outbox e inbox
- El relay (`ProcesadorOutbox`) toma lotes de 20 filas pendientes con `FOR UPDATE SKIP LOCKED` dentro de una
  transacción y aparta una fila (`fallido_en`) tras 10 intentos con el broker disponible (M4,
  `docs/DESIGN.md` §21.1). El inbox (`ProcesadorMensajeIntegracion`) guarda la fila de `eventos_procesados` y el
  efecto en una sola transacción.
