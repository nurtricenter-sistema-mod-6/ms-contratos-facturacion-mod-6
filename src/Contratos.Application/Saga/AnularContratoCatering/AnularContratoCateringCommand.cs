using Contratos.Domain.Shared;
using MediatR;

namespace Contratos.Application.Saga.AnularContratoCatering;

// S22: compensación de la saga (calendario.rechazado).
public sealed record AnularContratoCateringCommand(
    Guid ContratoId,
    MotivoAnulacion Motivo,
    string Descripcion) : IRequest;
