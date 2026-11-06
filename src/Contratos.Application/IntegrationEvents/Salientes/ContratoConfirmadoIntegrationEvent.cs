using Contratos.Domain.Shared;

namespace Contratos.Application.IntegrationEvents.Salientes;

// BC3 -> informativo (ESTADO-IMPLEMENTACION.md §5.1, S22): marca el fin de la
// saga de catering. La factura viaja aparte en factura.emitida.
public sealed record ContratoConfirmadoIntegrationEvent(
    Guid ContratoId,
    Guid PacienteId,
    TipoServicio TipoServicio,
    Guid FacturaId,
    DateTimeOffset FechaConfirmacion);
