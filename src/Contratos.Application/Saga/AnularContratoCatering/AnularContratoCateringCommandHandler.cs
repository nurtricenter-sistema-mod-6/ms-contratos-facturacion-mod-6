using Contratos.Application.Ports;
using Contratos.Domain.Shared;
using Joseco.DDD.Core.Abstractions;
using MediatR;

namespace Contratos.Application.Saga.AnularContratoCatering;

// Saga de catering, paso 2b: el contrato pendiente pasa a ANULADO y se publica
// contrato.anulado. No hay factura que compensar: se emite al confirmar.
//
// Idempotente (M6): un contrato desconocido o que ya no está pendiente no
// tiene efecto.
public sealed class AnularContratoCateringCommandHandler(
    IContratoRepository contratoRepository,
    IUnitOfWork unitOfWork) : IRequestHandler<AnularContratoCateringCommand>
{
    public async Task Handle(AnularContratoCateringCommand request, CancellationToken cancellationToken)
    {
        var contrato = await contratoRepository.GetByIdAsync(request.ContratoId);
        if (contrato is null || contrato.Estado != EstadoContrato.PENDIENTE_CONFIRMACION)
            return;

        contrato.Anular(request.Motivo, request.Descripcion);

        await unitOfWork.CommitAsync(cancellationToken);
    }
}
