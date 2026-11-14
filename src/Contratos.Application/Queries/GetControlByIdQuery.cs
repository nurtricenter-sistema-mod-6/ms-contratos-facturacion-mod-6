using MediatR;

namespace Contratos.Application.Queries;

// S27 (REGLAS-MINIMAS A5): pagar un control devuelve el control como lo devuelve
// la lectura de los controles del paciente.
public sealed record GetControlByIdQuery(Guid ControlId) : IRequest<ControlDto>;
