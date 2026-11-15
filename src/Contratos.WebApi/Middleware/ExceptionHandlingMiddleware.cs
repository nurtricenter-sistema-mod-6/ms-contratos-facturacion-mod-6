using Contratos.Application.Errors;
using Joseco.DDD.Core.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Contratos.WebApi.Middleware;

// DESIGN.md §13 y §13.4 (REGLAS-MINIMAS D2, S19): el único punto
// donde una excepción se vuelve un error HTTP. Ninguna entrada del cliente
// produce un 500 y todo error responde {codigo, mensaje}.
// Los casos genéricos usan el catálogo común (S27, REGLAS-MINIMAS §2.2 D2.1).
// - DomainException: su ErrorType decide el estado (NotFound y Problem: S27, 400 y 409;
//   el 404 queda solo para un path inexistente, nunca 422).
// - Cuerpo demasiado grande (Kestrel o límite de formulario): 413.
// - ArgumentException: 400 VALOR_INVALIDO (DESIGN.md §13.5, Entity(Guid.Empty) de Joseco), sin
//   el texto de la excepción.
// - DbUpdateException: carrera contra un índice único o una FK -> 409; texto o
//   número fuera de rango -> 400; token de concurrencia (saga) -> 409
//   CONFLICTO_DE_CONCURRENCIA.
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
        catch (Exception ex) when (EsCuerpoDemasiadoGrande(ex))
        {
            logger.LogWarning(ex, "Cuerpo demasiado grande en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, ErroresGenericos.SolicitudDemasiadoGrande);
        }
        catch (BadHttpRequestException ex)
        {
            // Cuerpo ilegible a nivel HTTP (fin inesperado, cabeceras inválidas).
            logger.LogWarning(ex, "Solicitud HTTP inválida en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, ErroresGenericos.SolicitudInvalida);
        }
        catch (ArgumentException ex)
        {
            // Red de seguridad (DESIGN.md §13.5): Entity(Guid.Empty) del núcleo lanza
            // ArgumentException, no DomainException.
            logger.LogWarning(ex, "ArgumentException traducida a 400 (DESIGN.md §13.5)");
            await EscribirAsync(context, ErroresGenericos.ValorInvalido);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "Conflicto de concurrencia en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, ErroresGenericos.ConflictoDeConcurrencia);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && TraducirErrorDeBase(pg) is { } error)
        {
            logger.LogWarning(ex, "DbUpdateException {SqlState} ({Restriccion}) traducida a {Status}", pg.SqlState, pg.ConstraintName, error.Status);
            await EscribirAsync(context, error);
        }
        catch (Exception ex) when (EsBaseNoDisponible(ex))
        {
            logger.LogError(ex, "Base de datos no disponible en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, ErroresGenericos.ServicioNoDisponible);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // El cliente cerró la conexión: no hay a quién responder.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Excepción no controlada en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, ErroresGenericos.ErrorInterno);
        }
    }

    // El índice único de C3 devuelve el mismo código de catálogo que su
    // comprobación previa; el mensaje nunca incluye texto de Postgres.
    private static ErrorGenerico? TraducirErrorDeBase(PostgresException pg) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation when pg.ConstraintName == "ux_contratos_catering_activo_por_paciente" =>
            new(StatusCodes.Status409Conflict, ContratosErrors.CateringYaActivo().Code, ContratosErrors.CateringYaActivo().Description),
        PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation => ErroresGenericos.ConflictoDeDatos,
        PostgresErrorCodes.StringDataRightTruncation or PostgresErrorCodes.NumericValueOutOfRange => ErroresGenericos.DatoFueraDeRango,
        _ => null
    };

    // Kestrel lanza BadHttpRequestException(413) al pasar MaxRequestBodySize; el lector
    // de formularios lanza InvalidDataException al pasar sus límites (multipart).
    private static bool EsCuerpoDemasiadoGrande(Exception ex) => ex switch
    {
        BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => true,
        InvalidDataException => true,
        _ => false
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
        ErrorType.NotFound => StatusCodes.Status400BadRequest, // S27: el 404 es solo para un path inexistente
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Problem => StatusCodes.Status409Conflict, // S19: los errores de negocio son 400 o 409, nunca 422
        _ => StatusCodes.Status400BadRequest
    };

    private static Task EscribirAsync(HttpContext context, ErrorGenerico error) =>
        EscribirAsync(context, error.Status, error.Codigo, error.Mensaje);

    private static async Task EscribirAsync(HttpContext context, int status, string codigo, string mensaje)
    {
        if (context.Response.HasStarted)
            return;

        context.Response.Clear();
        await RespuestasDeError.EscribirAsync(context.Response, status, codigo, mensaje);
    }
}
