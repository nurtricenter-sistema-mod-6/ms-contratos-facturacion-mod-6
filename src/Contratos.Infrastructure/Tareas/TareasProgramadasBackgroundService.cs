using Contratos.Application.Configuration;
using Contratos.Application.Contratos.CompletarContratosVencidos;
using Contratos.Application.Saga.AnularContratosSinRespuesta;
using Contratos.Infrastructure.Correlacion;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Contratos.Infrastructure.Tareas;

public sealed class TareasOptions
{
    public const string SeccionConfiguracion = "Tareas";

    public bool Habilitado { get; set; } = true;

    // Cada cuánto se revisan los pendientes sin respuesta.
    public int IntervaloSegundos { get; set; } = 60;
}

// Proceso programado de BC3:
// - Saga de catering, paso 3: en cada ciclo anula con TIMEOUT los contratos de catering que
//   ms-catering no confirmó ni rechazó a tiempo.
// - C12: una vez por día de La Paz (al arrancar y cuando cambia la fecha)
//   completa los contratos vencidos y publica contrato.completado.
// Cada comando corre en su propio scope y commit: si uno falla, el siguiente
// ciclo lo vuelve a intentar.
public sealed class TareasProgramadasBackgroundService(
    IServiceScopeFactory scopeFactory,
    TimeProvider reloj,
    IOptions<TareasOptions> opciones,
    ILogger<TareasProgramadasBackgroundService> logger) : BackgroundService
{
    private DateOnly? _ultimoDiaCompletado;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!opciones.Value.Habilitado)
            return;

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, opciones.Value.IntervaloSegundos)), reloj);
        do
        {
            await EjecutarCicloAsync(stoppingToken);
        }
        while (await EsperarAsync(timer, stoppingToken));
    }

    public async Task EjecutarCicloAsync(CancellationToken ct)
    {
        // H3 (5): cada ejecución abre su propio id de correlación; los eventos que escribe
        // (contrato.anulado por TIMEOUT, contrato.completado) lo llevan en el outbox.
        var correlationId = ContextoDeCorrelacion.Nuevo();
        using var contexto = ContextoDeCorrelacion.Establecer(correlationId);
        using var scopeDeLog = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId });

        await IntentarAsync("anular contratos sin respuesta", async sender =>
        {
            var anulados = await sender.Send(new AnularContratosSinRespuestaCommand(), ct);
            if (anulados > 0)
                logger.LogInformation("[Tareas] {Cantidad} contrato(s) anulado(s) por TIMEOUT.", anulados);
        });

        var hoy = ZonaNegocio.Hoy(reloj);
        if (_ultimoDiaCompletado == hoy)
            return;

        var completado = await IntentarAsync("completar contratos vencidos", async sender =>
        {
            var completados = await sender.Send(new CompletarContratosVencidosCommand(), ct);
            logger.LogInformation("[Tareas] Cierre del {Dia}: {Cantidad} contrato(s) completado(s).", hoy, completados);
        });

        if (completado)
            _ultimoDiaCompletado = hoy;
    }

    private async Task<bool> IntentarAsync(string tarea, Func<ISender, Task> accion)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await accion(scope.ServiceProvider.GetRequiredService<ISender>());
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Incluye la carrera con una respuesta de la saga (DbUpdateConcurrencyException):
            // el siguiente ciclo ya ve el estado nuevo.
            logger.LogWarning(ex, "[Tareas] No se pudo {Tarea}; se reintenta en el siguiente ciclo.", tarea);
            return false;
        }
    }

    private static async Task<bool> EsperarAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
