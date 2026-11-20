namespace Contratos.Application.IntegrationEvents.Entrantes;

// BC4 -> BC3 por RabbitMQ (calendario.rechazado, snake_case). Catálogo de eventos §5.1.
public sealed record CalendarioRechazadoIntegrationEvent(
    Guid? ContratoId,
    Guid PacienteId,
    string? MotivoCodigo,
    string? Motivo);
