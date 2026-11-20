using Contratos.Application.IntegrationEvents.Entrantes;
using Contratos.Application.Ports;
using Contratos.Application.Saga.AnularContratoCatering;
using Contratos.Domain.Shared;
using MediatR;

namespace Contratos.Application.Integracion.Manejadores;

// calendario.rechazado (ms-catering): compensa la saga anulando el contrato (saga, paso 2b).
public sealed class CalendarioRechazadoManejador(ISender sender) : IManejadorEventoIntegracion
{
    public string RoutingKey => "calendario.rechazado";

    public Task ManejarAsync(string payloadJson, CancellationToken ct)
    {
        var evento = JsonEntrante.Leer<CalendarioRechazadoIntegrationEvent>(payloadJson, JsonEntrante.SnakeCase);
        var contratoId = JsonEntrante.Requerido(evento.ContratoId, "contrato_id");

        // El motivo de BC4 se conserva tal cual dentro de la descripción; el
        // código del contrato.anulado es siempre CALENDARIO_RECHAZADO.
        var descripcion = string.Join(": ", new[] { evento.MotivoCodigo, evento.Motivo }
            .Where(parte => !string.IsNullOrWhiteSpace(parte)));

        return sender.Send(
            new AnularContratoCateringCommand(contratoId, MotivoAnulacion.CALENDARIO_RECHAZADO, descripcion),
            ct);
    }
}
