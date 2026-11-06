namespace Contratos.Application.Configuration;

// S22: plazo que tiene ms-catering para responder a servicio.contratado antes
// de que el job anule el contrato con TIMEOUT.
public sealed class SagaOptions
{
    public const string SeccionConfiguracion = "Saga";

    public int TimeoutMinutos { get; set; } = 10;
}
