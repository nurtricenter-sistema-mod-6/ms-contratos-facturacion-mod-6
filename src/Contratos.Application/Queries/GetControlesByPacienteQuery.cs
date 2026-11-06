using MediatR;

namespace Contratos.Application.Queries;

public sealed record GetControlesByPacienteQuery(Guid PacienteId) : IRequest<IReadOnlyCollection<ControlDto>>;

public sealed record ControlDto(
    Guid ControlId,
    Guid EvaluacionId,
    DateOnly Fecha,
    decimal Cobro,
    string Moneda,
    bool Pagado,
    Guid FacturaId,
    // S23: en UTC-4 (America/La_Paz), con desplazamiento -04:00.
    DateTimeOffset FechaCreacion,
    DateTimeOffset FechaModificacion);
