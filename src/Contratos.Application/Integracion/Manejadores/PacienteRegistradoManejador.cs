using Contratos.Application.Integracion.ProcesarPacienteRegistrado;
using Contratos.Application.IntegrationEvents.Entrantes;
using Contratos.Application.Ports;
using MediatR;

namespace Contratos.Application.Integracion.Manejadores;

// paciente.registrado (ms-pacientes-evaluacion): llega por RabbitMQ y se traduce
// al comando ProcesarPacienteRegistradoCommand.
public sealed class PacienteRegistradoManejador(ISender sender) : IManejadorEventoIntegracion
{
    public string RoutingKey => "paciente.registrado";

    public Task ManejarAsync(string payloadJson, CancellationToken ct)
    {
        var evento = JsonEntrante.Leer<PacienteRegistradoIntegrationEvent>(payloadJson, JsonEntrante.CamelCase);
        // M3 (INC-17): un pacienteId ausente o vacío incumple el contrato y va directo a la DLQ.
        var pacienteId = JsonEntrante.Requerido(evento.PacienteId, "pacienteId");
        return sender.Send(new ProcesarPacienteRegistradoCommand(pacienteId, evento.Nombre, evento.NroIdentificacion ?? string.Empty), ct);
    }
}
