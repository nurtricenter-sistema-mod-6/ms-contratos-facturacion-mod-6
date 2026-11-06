namespace Contratos.Application.IntegrationEvents.Entrantes;

// BC4 -> BC3 por RabbitMQ (calendario.creado, snake_case). Para la saga (S22)
// solo importa contrato_id, el campo que se agregó en ESTADO-IMPLEMENTACION.md §5.1;
// el resto del payload se ignora.
public sealed record CalendarioCreadoIntegrationEvent(
    Guid CalendarioId,
    Guid? ContratoId,
    Guid PacienteId);
