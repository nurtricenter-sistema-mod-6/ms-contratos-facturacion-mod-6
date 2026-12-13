using Contratos.Infrastructure.Correlacion;

namespace Contratos.WebApi.Middleware;

// H3 (2): primero del pipeline. Toma X-Correlation-Id si es válido (si no, genera uno; nunca
// rechaza), lo deja como contexto de la petición (outbox y logs) y lo devuelve en toda
// respuesta, también en las de error que escriben los middlewares de más adentro.
public sealed class CorrelacionMiddleware(RequestDelegate next, ILogger<CorrelacionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var id = ContextoDeCorrelacion.ValidoONuevo(context.Request.Headers[ContextoDeCorrelacion.Cabecera].ToString());

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[ContextoDeCorrelacion.Cabecera] = id;
            return Task.CompletedTask;
        });

        using var contexto = ContextoDeCorrelacion.Establecer(id);
        using var scopeDeLog = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id });
        await next(context);
    }
}
