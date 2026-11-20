using Contratos.Domain.Shared;

namespace Contratos.Application.IntegrationEvents.Salientes;

// BC3 -> informativo (catálogo de eventos §5.1): marca el fin de la
// saga de catering. La factura viaja aparte en factura.emitida.
public sealed record ContratoConfirmadoIntegrationEvent(
    Guid ContratoId,
    Guid PacienteId,
    TipoServicio TipoServicio,
    Guid FacturaId,
    DateTimeOffset FechaConfirmacion);
