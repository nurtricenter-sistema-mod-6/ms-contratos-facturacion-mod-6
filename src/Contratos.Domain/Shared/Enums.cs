namespace Contratos.Domain.Shared;

public enum TipoServicio
{
    EVALUACION,
    ASESORAMIENTO,
    CATERING
}

public enum EstadoContrato
{
    ACTIVO,
    COMPLETADO,
    CANCELADO,
    // S22: contrato de catering a la espera del calendario (saga).
    PENDIENTE_CONFIRMACION,
    // S22: compensación: el calendario se rechazó o nunca respondió.
    ANULADO
}

public enum MotivoAnulacion
{
    CALENDARIO_RECHAZADO,
    TIMEOUT
}

public enum EstadoFactura
{
    EMITIDA,
    PAGADA,
    ANULADA
}

public enum OrigenFactura
{
    CONTRATACION,
    CONTROL_ADICIONAL
}
