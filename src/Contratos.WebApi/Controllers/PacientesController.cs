using Contratos.Application.Queries;
using Contratos.WebApi.Seguridad;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Contratos.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "admin,paciente")]
[Route("api/pacientes")]
public sealed class PacientesController(ISender sender) : ControllerBase
{
    // Lista vacía y 200, nunca 404: la ausencia de facturas es una respuesta
    // legítima sobre un paciente que existe (§11.3).
    [HttpGet("{pacienteId}/facturas")]
    public async Task<IActionResult> ListarFacturas(Guid pacienteId, CancellationToken ct)
    {
        if (!Pertenencia.PuedeAcceder(User, pacienteId))
            return RecursoAjeno();

        var facturas = await sender.Send(new GetFacturasByPacienteQuery(pacienteId), ct);
        return Ok(facturas);
    }

    [HttpGet("{pacienteId}/controles")]
    public async Task<IActionResult> ListarControles(Guid pacienteId, CancellationToken ct)
    {
        if (!Pertenencia.PuedeAcceder(User, pacienteId))
            return RecursoAjeno();

        var controles = await sender.Send(new GetControlesByPacienteQuery(pacienteId), ct);
        return Ok(controles);
    }

    // S4: la pertenencia se comprueba antes de leer, así un paciente no distingue un id
    // inexistente de uno ajeno (§13.4).
    private ObjectResult RecursoAjeno() =>
        StatusCode(StatusCodes.Status403Forbidden, new
        {
            codigo = "ACCESO_DENEGADO", // S26: el mismo código que la denegación por rol en todo el sistema
            mensaje = "El paciente solo puede consultar sus propias facturas y controles.",
        });
}
