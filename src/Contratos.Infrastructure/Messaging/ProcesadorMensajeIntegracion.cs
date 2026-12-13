using System.Text.Json;
using Contratos.Application.Ports;
using Contratos.Infrastructure.Correlacion;
using Contratos.Infrastructure.Inbox;
using Contratos.Infrastructure.Persistence;
using Joseco.DDD.Core.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Contratos.Infrastructure.Messaging;

// Lo que el broker debe hacer con una entrega ya procesada.
public enum ResultadoProcesamiento
{
    Confirmado,
    Duplicado,
    AlDeadLetter,
    Reintentar
}

// Inbox + despacho de un mensaje de integración, independiente de RabbitMQ para
// poder probarlo contra una base real. M5: la fila del inbox
// y todas las escrituras del manejador se confirman en UNA transacción, así que
// una caída entre ambas nunca deja el efecto aplicado sin la marca del inbox (ni
// la marca sin el efecto).
public sealed class ProcesadorMensajeIntegracion(
    IServiceScopeFactory scopeFactory,
    TimeProvider reloj,
    ILogger<ProcesadorMensajeIntegracion> logger)
{
    public async Task<ResultadoProcesamiento> ProcesarAsync(
        string routingKey, string messageId, string json, bool redelivered, CancellationToken ct, string? correlationId = null)
    {
        // H3 (4): el correlation_id del mensaje (si falta o es inválido, su message_id) es el
        // contexto del inbox, del efecto y de los eventos que el manejador escribe en el outbox.
        var id = ContextoDeCorrelacion.EsValido(correlationId) ? correlationId! : messageId;
        using var contexto = ContextoDeCorrelacion.Establecer(id);
        using var scopeDeLog = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id });

        try
        {
            using var scope = scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();

            if (await context.EventosProcesados.AnyAsync(e => e.MessageId == messageId, ct))
            {
                logger.LogInformation("[Inbox] Mensaje {MessageId} ({RoutingKey}) ya procesado; se ignora.", messageId, routingKey);
                return ResultadoProcesamiento.Duplicado;
            }

            var manejador = scope.ServiceProvider.GetServices<IManejadorEventoIntegracion>()
                .FirstOrDefault(m => m.RoutingKey == routingKey);
            if (manejador is null)
            {
                logger.LogError("[RabbitMQ] Sin manejador para '{RoutingKey}'; el mensaje va a la DLQ.", routingKey);
                return ResultadoProcesamiento.AlDeadLetter;
            }

            // El manejador resuelve el mismo DbContext del scope, así que cada
            // SaveChanges que haga (UnitOfWork, PacienteConocidoStore) entra en
            // esta transacción.
            await using var transaccion = await context.Database.BeginTransactionAsync(ct);

            await manejador.ManejarAsync(json, ct);

            context.EventosProcesados.Add(new EventoProcesado
            {
                MessageId = messageId,
                RoutingKey = routingKey,
                Payload = json,
                RecibidoEn = reloj.GetUtcNow().UtcDateTime,
            });
            await context.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);

            return ResultadoProcesamiento.Confirmado;
        }
        // M3: un payload que viola el contrato, o que rechaza una regla de negocio
        // (DomainException), va directo a la DLQ: reintentarlo fallaría igual.
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or DomainException)
        {
            logger.LogError(ex, "[RabbitMQ] Mensaje {MessageId} ({RoutingKey}) no cumple el contrato; va a la DLQ.", messageId, routingKey);
            return ResultadoProcesamiento.AlDeadLetter;
        }
        catch (Exception ex)
        {
            // M3: un fallo transitorio se reintenta una vez (también una carrera de
            // la saga, DbUpdateConcurrencyException: al reintentar, el contrato ya
            // no está pendiente y el manejador no tiene efecto). Una reentrega que
            // vuelve a fallar va a la DLQ.
            logger.LogError(ex, "[RabbitMQ] Error procesando {MessageId} ({RoutingKey}); redelivered={Redelivered}.",
                messageId, routingKey, redelivered);
            return redelivered ? ResultadoProcesamiento.AlDeadLetter : ResultadoProcesamiento.Reintentar;
        }
    }
}
