using Contratos.Application.IntegrationEvents.Entrantes;
using Contratos.Application.Ports;
using Contratos.Application.Saga.ConfirmarContratoCatering;
using MediatR;

namespace Contratos.Application.Integracion.Manejadores;

// calendario.creado (ms-catering): confirma el contrato de catering (S22, paso 2a).
public sealed class CalendarioCreadoManejador(ISender sender) : IManejadorEventoIntegracion
{
    public string RoutingKey => "calendario.creado";

    public Task ManejarAsync(string payloadJson, CancellationToken ct)
    {
        var evento = JsonEntrante.Leer<CalendarioCreadoIntegrationEvent>(payloadJson, JsonEntrante.SnakeCase);
        var contratoId = JsonEntrante.Requerido(evento.ContratoId, "contrato_id");
        return sender.Send(new ConfirmarContratoCateringCommand(contratoId), ct);
    }
}
