using Contratos.Application.Configuration;
using Contratos.Application.Ports;
using Contratos.Domain.Shared;
using Joseco.DDD.Core.Abstractions;
using MediatR;

namespace Contratos.Application.Saga.AnularContratosSinRespuesta;

// Saga de catering, paso 3: anula con TIMEOUT los contratos PENDIENTE_CONFIRMACION creados
// hace más de SagaOptions.TimeoutMinutos. Si un calendario.creado confirma
// uno de ellos a la vez, el token de concurrencia del contrato hace fallar
// este commit y el siguiente ciclo ya no lo encuentra pendiente.
public sealed class AnularContratosSinRespuestaCommandHandler(
    IContratoRepository contratoRepository,
    IUnitOfWork unitOfWork,
    TimeProvider reloj,
    SagaOptions sagaOptions) : IRequestHandler<AnularContratosSinRespuestaCommand, int>
{
    public async Task<int> Handle(AnularContratosSinRespuestaCommand request, CancellationToken cancellationToken)
    {
        var limite = reloj.GetUtcNow().AddMinutes(-sagaOptions.TimeoutMinutos);
        var pendientes = await contratoRepository.GetPendientesCreadosAntesDeAsync(limite);
        if (pendientes.Count == 0)
            return 0;

        var descripcion = $"ms-catering no respondió en {sagaOptions.TimeoutMinutos} minutos.";
        foreach (var contrato in pendientes)
            contrato.Anular(MotivoAnulacion.TIMEOUT, descripcion);

        await unitOfWork.CommitAsync(cancellationToken);
        return pendientes.Count;
    }
}
