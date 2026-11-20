using Contratos.Application.Configuration;
using Contratos.Application.Ports;
using Contratos.Domain.Facturas;
using Contratos.Domain.Shared;
using Joseco.DDD.Core.Abstractions;
using MediatR;

namespace Contratos.Application.Saga.ConfirmarContratoCatering;

// Saga de catering, paso 2a: el contrato pasa a ACTIVO y se emite su factura en el mismo
// commit (C5): "al momento de la contratación" es al confirmarse. El precio es
// el que quedó congelado en el contrato al contratar (C15/RN-26).
//
// Idempotente (M6): un contrato desconocido, ya ACTIVO o ya ANULADO no tiene
// efecto. Si el TIMEOUT ganó la carrera, ms-catering ya recibió contrato.anulado
// y descarta el calendario.
public sealed class ConfirmarContratoCateringCommandHandler(
    IContratoRepository contratoRepository,
    IFacturaRepository facturaRepository,
    FacturacionOptions facturacionOptions,
    IUnitOfWork unitOfWork,
    TimeProvider reloj) : IRequestHandler<ConfirmarContratoCateringCommand>
{
    public async Task Handle(ConfirmarContratoCateringCommand request, CancellationToken cancellationToken)
    {
        var contrato = await contratoRepository.GetByIdAsync(request.ContratoId);
        if (contrato is null || contrato.Estado != EstadoContrato.PENDIENTE_CONFIRMACION)
            return;

        var servicio = contrato.Servicio;
        var factura = Factura.Emitir(
            contrato.PacienteId,
            OrigenFactura.CONTRATACION,
            contrato.ContratoId.Value,
            [new DetalleLinea(servicio.Nombre, 1, servicio.Precio)],
            facturacionOptions.PorcentajeImpuesto,
            ZonaNegocio.Hoy(reloj));

        contrato.Confirmar(factura.FacturaId);

        await facturaRepository.AddAsync(factura);

        // C5: un solo commit publica FacturaEmitida y ContratoConfirmado.
        await unitOfWork.CommitAsync(cancellationToken);
    }
}
