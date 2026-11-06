namespace Contratos.Application.IntegrationEvents.Entrantes;

// BC4 -> BC3 por RabbitMQ (calendario.rechazado, snake_case). ESTADO-IMPLEMENTACION.md §5.1, S22.
public sealed record CalendarioRechazadoIntegrationEvent(
    Guid? ContratoId,
    Guid PacienteId,
    string? MotivoCodigo,
    string? Motivo);
