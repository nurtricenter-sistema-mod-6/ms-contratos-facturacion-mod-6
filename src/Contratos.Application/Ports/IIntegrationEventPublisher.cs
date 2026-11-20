namespace Contratos.Application.Ports;

// Implementación: OutboxIntegrationEventPublisher (Infrastructure), que guarda el
// evento en el outbox en la misma transacción que el agregado (M4, DESIGN.md §21).
public interface IIntegrationEventPublisher
{
    public Task PublishAsync<TEvent>(TEvent evento, CancellationToken ct = default) where TEvent : class;
}
