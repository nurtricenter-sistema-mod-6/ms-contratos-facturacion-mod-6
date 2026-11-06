using Contratos.Application.Errors;
using Joseco.DDD.Core.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Contratos.WebApi.Middleware;

// §12.1 del maestro y DESIGN.md §13.4 (REGLAS-MINIMAS D2, S19): el único punto
// donde una excepción se vuelve un error HTTP. Ninguna entrada del cliente
// produce un 500 y todo error responde {codigo, mensaje}.
// - DomainException: su ErrorType decide el estado (Problem -> 409, nunca 422).
// - ArgumentException: 400 (INC-S2, Entity(Guid.Empty) de Joseco).
// - DbUpdateException: carrera contra un índice único o una FK -> 409; texto o
//   número fuera de rango -> 400; token de concurrencia (saga) -> 409.
// - Base inalcanzable: 503 SERVICIO_NO_DISPONIBLE, el cliente puede reintentar.
// - Cualquier otra: 500 ERROR_INTERNO con mensaje fijo, solo para un bug real.
public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            logger.LogWarning(ex, "DomainException {Codigo}: {Mensaje}", ex.Error.Code, ex.Error.Description);
            await EscribirAsync(context, MapearHttpStatus(ex.Error.Type), ex.Error.Code, ex.Error.Description);
        }
        catch (ArgumentException ex)
        {
            // Red de seguridad de INC-S2: Entity(Guid.Empty) del núcleo lanza
            // ArgumentException, no DomainException.
            logger.LogWarning(ex, "ArgumentException traducida a 400 (INC-S2)");
            await EscribirAsync(context, StatusCodes.Status400BadRequest, "ARGUMENTO_INVALIDO", ex.Message);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "Conflicto de concurrencia en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, ConflictoDeDatos.Status, ConflictoDeDatos.Codigo, ConflictoDeDatos.Mensaje);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && TraducirErrorDeBase(pg) is { } error)
        {
            logger.LogWarning(ex, "DbUpdateException {SqlState} ({Restriccion}) traducida a {Status}", pg.SqlState, pg.ConstraintName, error.Status);
            await EscribirAsync(context, error.Status, error.Codigo, error.Mensaje);
        }
        catch (Exception ex) when (EsBaseNoDisponible(ex))
        {
            logger.LogError(ex, "Base de datos no disponible en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, StatusCodes.Status503ServiceUnavailable, "SERVICIO_NO_DISPONIBLE",
                "El servicio no está disponible en este momento. Intente nuevamente en unos segundos.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // El cliente cerró la conexión: no hay a quién responder.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Excepción no controlada en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, StatusCodes.Status500InternalServerError, "ERROR_INTERNO",
                "Error interno del servidor. Intente nuevamente o contacte al administrador.");
        }
    }

    private sealed record ErrorDeBase(string Codigo, string Mensaje, int Status);

    private static readonly ErrorDeBase ConflictoDeDatos =
        new("CONFLICTO_DE_DATOS", "La operación entra en conflicto con datos existentes.", StatusCodes.Status409Conflict);

    // El índice único de C3 devuelve el mismo código de catálogo que su
    // comprobación previa; el mensaje nunca incluye texto de Postgres.
    private static ErrorDeBase? TraducirErrorDeBase(PostgresException pg) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_contratos_catering_activo_por_paciente" =>
            new(ContratosErrors.CateringYaActivo().Code, ContratosErrors.CateringYaActivo().Description, StatusCodes.Status409Conflict),
        PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation => ConflictoDeDatos,
        PostgresErrorCodes.StringDataRightTruncation or PostgresErrorCodes.NumericValueOutOfRange =>
            new("DATO_FUERA_DE_RANGO", "Un valor de la solicitud excede la longitud o el rango permitido.", StatusCodes.Status400BadRequest),
        _ => null
    };

    private static bool EsBaseNoDisponible(Exception ex) => ex switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException => true,
        DbUpdateException { InnerException: { } inner } => EsBaseNoDisponible(inner),
        InvalidOperationException { InnerException: { } inner } => EsBaseNoDisponible(inner),
        _ => false
    };

    private static int MapearHttpStatus(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Failure => StatusCodes.Status400BadRequest,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Problem => StatusCodes.Status409Conflict, // S19: los errores de negocio son 400 o 409, nunca 422
        _ => StatusCodes.Status400BadRequest
    };

    private static async Task EscribirAsync(HttpContext context, int status, string codigo, string mensaje)
    {
        if (context.Response.HasStarted)
            return;

        context.Response.Clear();
        await RespuestasDeError.EscribirAsync(context.Response, status, codigo, mensaje);
    }
}
