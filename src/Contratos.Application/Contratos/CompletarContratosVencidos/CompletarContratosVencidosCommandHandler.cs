using Contratos.Application.Configuration;
using Contratos.Application.Ports;
using Joseco.DDD.Core.Abstractions;
using MediatR;

namespace Contratos.Application.Contratos.CompletarContratosVencidos;

// S16 (C12): el proceso programado es quien completa los contratos ACTIVO cuya
// vigencia terminó y publica contrato.completado. El cierre en la
// recontratación (ContratarServicioCommandHandler) queda solo como red de
// seguridad si el job todavía no corrió ese día.
public sealed class CompletarContratosVencidosCommandHandler(
    IContratoRepository contratoRepository,
    IUnitOfWork unitOfWork,
    TimeProvider reloj) : IRequestHandler<CompletarContratosVencidosCommand, int>
{
    public async Task<int> Handle(CompletarContratosVencidosCommand request, CancellationToken cancellationToken)
    {
        var hoy = ZonaNegocio.Hoy(reloj);
        var vencidos = await contratoRepository.GetActivosVencidosAsync(hoy);
        if (vencidos.Count == 0)
            return 0;

        foreach (var contrato in vencidos)
            contrato.Completar(hoy);

        await unitOfWork.CommitAsync(cancellationToken);
        return vencidos.Count;
    }
}
