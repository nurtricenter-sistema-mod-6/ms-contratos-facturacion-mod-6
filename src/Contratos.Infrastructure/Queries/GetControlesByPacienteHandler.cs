using Contratos.Application.Configuration;
using Contratos.Application.Queries;
using Contratos.Domain.Controles;
using Contratos.Domain.Shared;
using Contratos.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Contratos.Infrastructure.Queries;

public sealed class GetControlesByPacienteHandler(ContratosDbContext dbContext)
    : IRequestHandler<GetControlesByPacienteQuery, IReadOnlyCollection<ControlDto>>
{
    public async Task<IReadOnlyCollection<ControlDto>> Handle(GetControlesByPacienteQuery request, CancellationToken cancellationToken)
    {
        var pacienteId = PacienteId.From(request.PacienteId);

        return await ProyectarAsync(dbContext.ControlesAdicionales.AsNoTracking().Where(c => c.PacienteId == pacienteId), cancellationToken);
    }

    // Una sola proyección para la lista y para la lectura por id (S27).
    internal static async Task<List<ControlDto>> ProyectarAsync(IQueryable<ControlAdicional> query, CancellationToken cancellationToken)
    {
        var proyectados = await query
            .Select(c => new
            {
                c.ControlId,
                c.EvaluacionId,
                c.Fecha,
                CobroMonto = c.Cobro.Monto,
                CobroMoneda = c.Cobro.Moneda,
                c.Pagado,
                c.FacturaId,
                c.FechaCreacion,
                c.FechaModificacion
            })
            .ToListAsync(cancellationToken);

        return proyectados
            .Select(c => new ControlDto(
                c.ControlId.Value,
                c.EvaluacionId.Value,
                c.Fecha,
                c.CobroMonto,
                c.CobroMoneda,
                c.Pagado,
                c.FacturaId.Value,
                ZonaNegocio.EnZona(c.FechaCreacion),
                ZonaNegocio.EnZona(c.FechaModificacion)))
            .ToList();
    }
}
