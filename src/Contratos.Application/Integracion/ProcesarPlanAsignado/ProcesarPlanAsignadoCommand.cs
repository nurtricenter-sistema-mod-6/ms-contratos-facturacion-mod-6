using MediatR;

namespace Contratos.Application.Integracion.ProcesarPlanAsignado;

// Incluye PlanId (catálogo de eventos ESTADO-IMPLEMENTACION.md §5): sin él la réplica no distingue
// "reprocesan el mismo plan" de "llegó un plan distinto". `detalle` se
// recibe y se descarta antes de llegar aquí.
public sealed record ProcesarPlanAsignadoCommand(
    Guid PacienteId,
    Guid PlanId,
    DateOnly FechaInicio,
    int DuracionDias) : IRequest;
