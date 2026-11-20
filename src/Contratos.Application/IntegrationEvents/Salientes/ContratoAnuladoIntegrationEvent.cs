using Contratos.Domain.Shared;

namespace Contratos.Application.IntegrationEvents.Salientes;

// BC3 -> BC4 (descarta el calendario si llegó a crearse) y BC5 (borra la
// réplica del contrato). Catálogo de eventos §5.1.
public sealed record ContratoAnuladoIntegrationEvent(
    Guid ContratoId,
    Guid PacienteId,
    TipoServicio TipoServicio,
    MotivoAnulacion MotivoCodigo,
    string Motivo,
    DateTimeOffset FechaAnulacion);
