using MediatR;

namespace Contratos.Application.Queries;

// S27 (REGLAS-MINIMAS A5): crear, actualizar el precio o desactivar un servicio
// devuelve el servicio como lo devuelve la lectura del catálogo.
public sealed record GetServicioByIdQuery(Guid ServicioId) : IRequest<ServicioDto>;
