using Contratos.Application.Integracion.ProcesarPlanAsignado;
using Contratos.Application.IntegrationEvents.Entrantes;
using Contratos.Application.Ports;
using MediatR;

namespace Contratos.Application.Integracion.Manejadores;

// plan_nutricional.creado (ms-plan-nutricional): aporta fechaInicio y
// duracionDias del plan para derivar la vigencia del contrato de catering.
public sealed class PlanNutricionalCreadoManejador(ISender sender) : IManejadorEventoIntegracion
{
    public string RoutingKey => "plan_nutricional.creado";

    public Task ManejarAsync(string payloadJson, CancellationToken ct)
    {
        var evento = JsonEntrante.Leer<PlanNutricionalCreadoIntegrationEvent>(payloadJson, JsonEntrante.SnakeCase);
        // M3 (INC-17): un id ausente o vacío incumple el contrato y va directo a la DLQ.
        var pacienteId = JsonEntrante.Requerido(evento.PacienteId, "paciente_id");
        var planId = JsonEntrante.Requerido(evento.PlanId, "plan_id");
        return sender.Send(new ProcesarPlanAsignadoCommand(pacienteId, planId, evento.FechaInicio, evento.DuracionDias), ct);
    }
}
