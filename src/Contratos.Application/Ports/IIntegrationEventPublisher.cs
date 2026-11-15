namespace Contratos.Application.Ports;

// Única implementación hoy: LoggingIntegrationEventPublisher (Infrastructure),
// que serializa a JSON y escribe en el log (DESIGN.md §9 y §21).
public interface IIntegrationEventPublisher
{
    public Task PublishAsync<TEvent>(TEvent evento, CancellationToken ct = default) where TEvent : class;
}
