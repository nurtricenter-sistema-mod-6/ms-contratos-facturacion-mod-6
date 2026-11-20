namespace Contratos.Application.IntegrationEvents.Entrantes;

// BC4 -> BC3 por RabbitMQ (calendario.creado, snake_case). Para la saga
// solo importa contrato_id (catálogo de eventos §5.1);
// el resto del payload se ignora.
public sealed record CalendarioCreadoIntegrationEvent(
    Guid CalendarioId,
    Guid? ContratoId,
    Guid PacienteId);
