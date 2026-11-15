using System.Text.Json;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Application.Ports;
using Contratos.Infrastructure.Outbox;
using Contratos.Infrastructure.Persistence;

namespace Contratos.Infrastructure.Messaging;

// Reemplaza a LoggingIntegrationEventPublisher (DESIGN.md §21.1). No publica:
// agrega la fila a OutboxMessages en el MISMO DbContext. Las políticas corren
// dentro de UnitOfWork.CommitAsync, antes de SaveChangesAsync (DESIGN.md §14), así que
// el evento se guarda atómicamente con los agregados. La publicación real a
// RabbitMQ la hace OutboxPublisherBackgroundService.
public sealed class OutboxIntegrationEventPublisher(ContratosDbContext dbContext) : IIntegrationEventPublisher
{
    // Routing keys entidad.participio del exchange nurtricenter.events.
    private static readonly Dictionary<Type, string> RoutingKeys = new()
    {
        [typeof(ServicioContratadoIntegrationEvent)] = "servicio.contratado",
        [typeof(FacturaEmitidaIntegrationEvent)] = "factura.emitida",
        [typeof(ContratoCanceladoIntegrationEvent)] = "contrato.cancelado",
        [typeof(ContratoCompletadoIntegrationEvent)] = "contrato.completado",
        // S22: saga de contratación de catering (ESTADO-IMPLEMENTACION.md §5.1).
        [typeof(ContratoConfirmadoIntegrationEvent)] = "contrato.confirmado",
        [typeof(ContratoAnuladoIntegrationEvent)] = "contrato.anulado",
    };

    public Task PublishAsync<TEvent>(TEvent evento, CancellationToken ct = default) where TEvent : class
    {
        if (!RoutingKeys.TryGetValue(typeof(TEvent), out var routingKey))
            throw new InvalidOperationException($"El evento {typeof(TEvent).Name} no tiene routing key asignada.");

        dbContext.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Tipo = typeof(TEvent).Name,
            RoutingKey = routingKey,
            Payload = JsonSerializer.Serialize(evento, JsonEventos.Opciones),
            OcurridoEn = DateTime.UtcNow,
            ProcesadoEn = null,
        });

        return Task.CompletedTask;
    }
}
