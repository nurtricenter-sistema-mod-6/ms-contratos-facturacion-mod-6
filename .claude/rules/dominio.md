---
description: Reglas obligatorias al escribir o modificar la capa Domain de este microservicio
paths:
  - "src/*.Domain/**/*.cs"
  - "tests/*.Domain.Tests/**/*.cs"
---

# Reglas de la capa Domain

Fuente vinculante: `docs/DESIGN.md` §5 (modelo) y §6 (invariantes C1…C23), y las reglas comunes de `CLAUDE.md` §5.

## Encapsulamiento
- Propiedades con `private set` o solo getter. Ningún setter público.
- Colecciones: campo privado + `IReadOnlyCollection<T>` de solo lectura. La única es
  `Factura.Lineas => _lineas.AsReadOnly()` (`docs/DESIGN.md` §14.4).
- Constructor privado. Se crea con un método factory estático que valida.
- Las entidades hijas se crean **desde la raíz del agregado**, nunca por fuera (`LineaFactura`, desde `Factura.Emitir`).

## Invariantes
- Se comprueban dentro del agregado, antes de mutar estado.
- Cada una cita su código en el comentario: `// C11 (RN-25)`.
- Fallan lanzando `throw new DomainException(<Agregado>Errors.<Nombre>(...))`; los catálogos de Domain son
  `ContratoErrors`, `FacturaErrors`, `ServicioCatalogoErrors`, `ControlAdicionalErrors`, `MoneyErrors`,
  `VigenciaErrors`, `PagoErrors` y `LineaFacturaErrors`. Códigos y `ErrorType` exactos: `docs/DESIGN.md` §13.
  **Copiar el `ErrorType` de un error parecido es un bug**: un mismo código puede
  tener tipo distinto según quién lo lanza (`docs/DESIGN.md` §13.5).
- Desde `Domain` solo salen `ErrorType.Validation` y `ErrorType.Conflict`. Una
  precondición sobre una entidad hija del propio agregado es `Validation`, nunca `NotFound`.
- **No existe `Error.Validation(...)`** en `Joseco.DDD.Core`. Se usa el constructor:
  `new Error(codigo, mensaje, ErrorType.Validation, args)`.

## Prohibido en Domain
- `using Microsoft.EntityFrameworkCore` · `using MediatR` (salvo el `record : DomainEvent`,
  que hereda `INotification` desde el paquete) · `using Npgsql` · cualquier cosa de ASP.NET
  · `using System.Text.Json`. **El hook `guardian-capas` lo bloquea**, no es una petición.
- Excepciones nativas de .NET. Todo fallo esperable es `DomainException(Error)`.
  El middleware traduce `DomainException` y, como única excepción documentada,
  `ArgumentException` → 400 `VALOR_INVALIDO` (`docs/DESIGN.md` §13.5). Cualquier otra sale como 500.
- **Nunca `Parse`, siempre `TryParse`** (`docs/DESIGN.md` §13.5). Toda conversión de texto
  a enum, número, `Guid` o fecha usa `TryParse`; si falla, `DomainException` con código
  de catálogo. `Enum.Parse<T>(...)` sin guarda devuelve 500 donde debía devolver 400.
- `DateTime.Now` y `DateTime.UtcNow`. Recibir la fecha como parámetro (el «hoy» sale de
  `ZonaNegocio.Hoy(TimeProvider)`, D7) para que los tests sean deterministas (`docs/DESIGN.md` §5.6).
- `Guid` externo en el constructor de un agregado: `Entity(Guid.Empty)` del paquete
  lanza `ArgumentException`. Los IDs se generan con `Guid.NewGuid()` dentro del factory, y los ids tipados
  rechazan `Guid.Empty` en `From(Guid)` (C22, `ID_INVALIDO`).

## Value Objects
- `sealed record` con validación en el factory (`Money`, `Servicio`, `Vigencia`, `Pago` y los siete ids de
  `Shared/Ids.cs`). **No `record struct`**: los IDs tipados son de referencia, para que la ausencia sea `null`
  y no `default`.
- Todo VO de varios campos expone `Clonar()` con copia profunda y se clona al cambiar de dueño
  (`docs/DESIGN.md` §5.4).
- `Money` para todo importe. `decimal` suelto está prohibido, y `Money` valida su
  moneda contra la lista cerrada `{ BOB, USD }` (C18, `docs/DESIGN.md` §5.4).

## Eventos de dominio
- `sealed record <Nombre> : DomainEvent` en la carpeta del agregado (`Domain/<Agregado>/`, por ejemplo
  `Domain/Contratos/ServicioContratado.cs`). Lista en `docs/DESIGN.md` §8.1.
- Se registran con `AddDomainEvent(...)` dentro del agregado, en el mismo método que
  produce el cambio, después de validar.
- `DomainEvent.OccuredOn` va con una sola `r` y el paquete lo fija con `DateTime.Now`.
  **Ningún evento de integración lo lee**: las fechas salen del `TimeProvider`
  inyectado (D7): el día de negocio de La Paz o un instante en UTC-4 (`docs/DESIGN.md` §9.3).
