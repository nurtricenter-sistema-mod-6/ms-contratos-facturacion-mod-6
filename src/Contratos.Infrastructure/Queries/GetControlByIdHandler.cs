using Contratos.Application.Errors;
using Contratos.Application.Queries;
using Contratos.Domain.Shared;
using Contratos.Infrastructure.Persistence;
using Joseco.DDD.Core.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Contratos.Infrastructure.Queries;

public sealed class GetControlByIdHandler(ContratosDbContext dbContext)
    : IRequestHandler<GetControlByIdQuery, ControlDto>
{
    public async Task<ControlDto> Handle(GetControlByIdQuery request, CancellationToken cancellationToken)
    {
        var controlId = ControlId.From(request.ControlId);
        var query = dbContext.ControlesAdicionales.AsNoTracking().Where(c => c.ControlId == controlId);

        return (await GetControlesByPacienteHandler.ProyectarAsync(query, cancellationToken)).SingleOrDefault()
            ?? throw new DomainException(ControlesErrors.ControlNoEncontrado());
    }
}
