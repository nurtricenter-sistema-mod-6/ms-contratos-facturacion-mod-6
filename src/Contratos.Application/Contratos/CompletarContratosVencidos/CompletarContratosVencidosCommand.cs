using MediatR;

namespace Contratos.Application.Contratos.CompletarContratosVencidos;

// S16: lo envía el job TareasProgramadas una vez por día de La Paz. Devuelve
// cuántos contratos completó.
public sealed record CompletarContratosVencidosCommand : IRequest<int>;
