using Joseco.DDD.Core.Results;

namespace Contratos.Domain.Contratos;

public static class ContratoErrors
{
    public static Error PagoYaRegistrado() => new(
        "C13_PAGO_YA_REGISTRADO",
        "El contrato ya tiene un pago registrado.",
        ErrorType.Conflict);

    public static Error EstadoInvalido() => new(
        "C14_CONTRATO_ESTADO_INVALIDO",
        "El contrato debe estar en estado ACTIVO para realizar esta operación.",
        ErrorType.Conflict);

    public static Error NoCancelable() => new(
        "C14_CONTRATO_NO_CANCELABLE",
        "Solo se puede cancelar un contrato en estado ACTIVO.",
        ErrorType.Conflict);

    public static Error NoCompletable() => new(
        "C12_CONTRATO_NO_COMPLETABLE",
        "Solo se completa un contrato ACTIVO cuya vigencia ya terminó.",
        ErrorType.Conflict);

    // C4 (RN-01b, S16): un contrato de catering dura 15 o 30 días. Se movió de
    // ContratarServicioCommandHandler al agregado.
    public static Error DuracionInvalida() => new(
        "C4_DURACION_INVALIDA",
        "La duración del plan alimenticio debe ser de 15 o 30 días.",
        ErrorType.Validation);

    // C23 (S22): saga de contratación de catering.
    public static Error CateringRequiereConfirmacion() => new(
        "C23_CATERING_REQUIERE_CONFIRMACION",
        "Un contrato de catering nace pendiente de confirmación: se factura al confirmarse el calendario.",
        ErrorType.Validation);

    public static Error ServicioNoEsCatering() => new(
        "C23_SERVICIO_NO_ES_CATERING",
        "Solo un servicio de catering pasa por la confirmación del calendario.",
        ErrorType.Validation);

    public static Error NoConfirmable() => new(
        "C23_CONTRATO_NO_CONFIRMABLE",
        "Solo se confirma un contrato en estado PENDIENTE_CONFIRMACION.",
        ErrorType.Conflict);

    public static Error NoAnulable() => new(
        "C23_CONTRATO_NO_ANULABLE",
        "Solo se anula un contrato en estado PENDIENTE_CONFIRMACION.",
        ErrorType.Conflict);
}
