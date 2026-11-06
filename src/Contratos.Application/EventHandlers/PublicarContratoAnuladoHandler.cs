using Contratos.Application.Configuration;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Application.Ports;
using Contratos.Domain.Contratos;
using MediatR;

namespace Contratos.Application.EventHandlers;

// Política de §8.2: traductora pura. La fecha se toma del reloj inyectado, en UTC-4 (S21).
public sealed class PublicarContratoAnuladoHandler(
    IIntegrationEventPublisher integrationEventPublisher,
    TimeProvider reloj) : INotificationHandler<ContratoAnulado>
{
    public Task Handle(ContratoAnulado notification, CancellationToken cancellationToken)
    {
        var evento = new ContratoAnuladoIntegrationEvent(
            notification.ContratoId.Value,
            notification.PacienteId.Value,
            notification.TipoServicio,
            notification.Motivo,
            notification.Descripcion,
            ZonaNegocio.Ahora(reloj));

        return integrationEventPublisher.PublishAsync(evento, cancellationToken);
    }
}
