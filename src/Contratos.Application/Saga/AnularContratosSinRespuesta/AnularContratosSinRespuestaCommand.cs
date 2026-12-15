using MediatR;

namespace Contratos.Application.Saga.AnularContratosSinRespuesta;

// Saga de catering, paso 3: lo envía el job TareasProgramadas en cada ciclo. Devuelve
// cuántos contratos anuló.
public sealed record AnularContratosSinRespuestaCommand : IRequest<int>;
