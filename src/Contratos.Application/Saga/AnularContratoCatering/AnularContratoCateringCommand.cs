using Contratos.Domain.Shared;
using MediatR;

namespace Contratos.Application.Saga.AnularContratoCatering;

// Compensación de la saga (calendario.rechazado).
public sealed record AnularContratoCateringCommand(
    Guid ContratoId,
    MotivoAnulacion Motivo,
    string Descripcion) : IRequest;
