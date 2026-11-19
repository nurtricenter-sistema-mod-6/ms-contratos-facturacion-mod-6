using Contratos.Application.Contratos.CancelarContrato;
using Contratos.Application.Contratos.ContratarServicio;
using Contratos.Application.Contratos.RegistrarPago;
using Contratos.Application.Queries;
using Contratos.Domain.Shared;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Contratos.WebApi.Controllers;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/contratos")]
// S27 (REGLAS-MINIMAS A5): toda escritura responde 200 con el contrato tal como
// lo devuelve GET /api/contratos/{id}.
public sealed class ContratosController(ISender sender) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Contratar([FromBody] ContratarServicioCommand command, CancellationToken ct)
    {
        var resultado = await sender.Send(command, ct);
        return Ok(await sender.Send(new GetContratoByIdQuery(resultado.ContratoId), ct));
    }

    [HttpPost("{id}/pago")]
    public async Task<IActionResult> RegistrarPago(Guid id, [FromBody] RegistrarPagoBody body, CancellationToken ct)
    {
        await sender.Send(new RegistrarPagoCommand(id, body.Monto, body.Moneda, body.Referencia), ct);
        return Ok(await sender.Send(new GetContratoByIdQuery(id), ct));
    }

    [HttpPost("{id}/cancelar")]
    public async Task<IActionResult> Cancelar(Guid id, CancellationToken ct)
    {
        await sender.Send(new CancelarContratoCommand(id), ct);
        return Ok(await sender.Send(new GetContratoByIdQuery(id), ct));
    }

    // INC-33: desde y hasta son obligatorios. Sin [BindRequired] un parámetro ausente
    // se enlaza como DateOnly.MinValue y la lista responde 200 []; así responde
    // 400 SOLICITUD_INVALIDA con el nombre del campo (DESIGN.md §11.2).
    [HttpGet]
    public async Task<IActionResult> Listar(
        [FromQuery, BindRequired] DateOnly desde, [FromQuery, BindRequired] DateOnly hasta,
        [FromQuery] EstadoContrato? estado, CancellationToken ct)
    {
        var contratos = await sender.Send(new GetContratosQuery(desde, hasta, estado), ct);
        return Ok(contratos);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> ObtenerPorId(Guid id, CancellationToken ct)
    {
        var contrato = await sender.Send(new GetContratoByIdQuery(id), ct);
        return Ok(contrato);
    }
}

public sealed record RegistrarPagoBody(decimal Monto, string Moneda, string? Referencia);
