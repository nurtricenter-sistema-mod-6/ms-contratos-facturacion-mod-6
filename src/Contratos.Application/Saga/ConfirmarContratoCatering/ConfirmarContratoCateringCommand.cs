using MediatR;

namespace Contratos.Application.Saga.ConfirmarContratoCatering;

// S22: ms-catering creó el calendario del contrato (calendario.creado).
public sealed record ConfirmarContratoCateringCommand(Guid ContratoId) : IRequest;
