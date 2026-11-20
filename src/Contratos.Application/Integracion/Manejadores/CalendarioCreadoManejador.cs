using Contratos.Application.IntegrationEvents.Entrantes;
using Contratos.Application.Ports;
using Contratos.Application.Saga.ConfirmarContratoCatering;
using MediatR;

namespace Contratos.Application.Integracion.Manejadores;

// calendario.creado (ms-catering): confirma el contrato de catering (saga, paso 2a).
// Un calendario creado por un admin trae contrato_id null, un caso válido
// del catálogo de eventos (§5) que no pertenece a la saga: se confirma sin efecto (el inbox
// guarda el mensaje) y no va a la DLQ. Un contrato_id presente pero vacío sí incumple el
// contrato (M3).
public sealed class CalendarioCreadoManejador(ISender sender) : IManejadorEventoIntegracion
{
    public string RoutingKey => "calendario.creado";

    public Task ManejarAsync(string payloadJson, CancellationToken ct)
    {
        var evento = JsonEntrante.Leer<CalendarioCreadoIntegrationEvent>(payloadJson, JsonEntrante.SnakeCase);
        if (evento.ContratoId is null)
            return Task.CompletedTask;

        var contratoId = JsonEntrante.Requerido(evento.ContratoId, "contrato_id");
        return sender.Send(new ConfirmarContratoCateringCommand(contratoId), ct);
    }
}
