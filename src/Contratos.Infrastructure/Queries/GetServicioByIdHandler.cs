using Contratos.Application.Errors;
using Contratos.Application.Queries;
using Contratos.Domain.Shared;
using Contratos.Infrastructure.Persistence;
using Joseco.DDD.Core.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Contratos.Infrastructure.Queries;

public sealed class GetServicioByIdHandler(ContratosDbContext dbContext)
    : IRequestHandler<GetServicioByIdQuery, ServicioDto>
{
    public async Task<ServicioDto> Handle(GetServicioByIdQuery request, CancellationToken cancellationToken)
    {
        var servicioId = ServicioCatalogoId.From(request.ServicioId);
        var query = dbContext.ServiciosCatalogo.AsNoTracking().Where(s => s.ServicioId == servicioId);

        return (await GetServiciosHandler.ProyectarAsync(query, cancellationToken)).SingleOrDefault()
            ?? throw new DomainException(CatalogoErrors.ServicioNoEncontrado());
    }
}
