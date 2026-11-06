using Contratos.Domain.Shared;
using Joseco.DDD.Core.Abstractions;
using Joseco.DDD.Core.Results;

namespace Contratos.Domain.Contratos;

public sealed class Contrato : AggregateRoot
{
    public ContratoId ContratoId { get; }
    public PacienteId PacienteId { get; }
    public Servicio Servicio { get; private set; }
    public DateOnly FechaContratacion { get; }
    public Vigencia Vigencia { get; private set; }
    public EstadoContrato Estado { get; private set; }
    // S22: es null mientras un contrato de catering está PENDIENTE_CONFIRMACION;
    // la factura se emite cuando la saga lo confirma.
    public FacturaId? FacturaId { get; private set; }
    public Pago? Pago { get; private set; }

    // S23: las fija la capa de persistencia, nunca un handler.
    public DateTimeOffset FechaCreacion { get; private set; }
    public DateTimeOffset FechaModificacion { get; private set; }

    private Contrato()
    {
        ContratoId = null!;
        PacienteId = null!;
        Servicio = null!;
        Vigencia = null!;
    } // EF Core

    private Contrato(
        ContratoId contratoId,
        PacienteId pacienteId,
        Servicio servicio,
        Vigencia vigencia,
        FacturaId? facturaId,
        EstadoContrato estado,
        DateOnly hoy)
        : base(contratoId.Value)
    {
        ContratoId = contratoId;
        PacienteId = pacienteId;
        Servicio = servicio;
        FechaContratacion = hoy;
        Vigencia = vigencia;
        FacturaId = facturaId;
        Estado = estado;
    }

    // EVALUACION y ASESORAMIENTO: nacen ACTIVO con su factura (C5) y no pasan
    // por la saga de catering.
    public static Contrato Contratar(
        ContratoId contratoId,
        PacienteId pacienteId,
        Servicio servicio,
        Vigencia vigencia,
        FacturaId facturaId,
        DateOnly hoy)
    {
        // C23 (S22): el catering lo confirma el calendario; nunca nace ACTIVO.
        if (servicio.Tipo == TipoServicio.CATERING)
            throw new DomainException(ContratoErrors.CateringRequiereConfirmacion());

        var contrato = new Contrato(
            contratoId, pacienteId, servicio.Clonar(), vigencia.Clonar(), facturaId, EstadoContrato.ACTIVO, hoy);
        contrato.RegistrarServicioContratado();
        return contrato;
    }

    // CATERING (S22): nace PENDIENTE_CONFIRMACION y sin factura.
    public static Contrato ContratarCatering(
        ContratoId contratoId,
        PacienteId pacienteId,
        Servicio servicio,
        Vigencia vigencia,
        DateOnly hoy)
    {
        // C23 (S22): solo el catering espera al calendario.
        if (servicio.Tipo != TipoServicio.CATERING)
            throw new DomainException(ContratoErrors.ServicioNoEsCatering());

        // C4 (RN-01b, S16): un contrato de catering dura 15 o 30 días.
        if (vigencia.DuracionDias is not (15 or 30))
            throw new DomainException(ContratoErrors.DuracionInvalida());

        var contrato = new Contrato(
            contratoId, pacienteId, servicio.Clonar(), vigencia.Clonar(), null, EstadoContrato.PENDIENTE_CONFIRMACION, hoy);
        contrato.RegistrarServicioContratado();
        return contrato;
    }

    private void RegistrarServicioContratado() =>
        AddDomainEvent(new ServicioContratado(
            ContratoId,
            PacienteId,
            Servicio.Tipo,
            Vigencia.DuracionDias,
            Vigencia.FechaInicio));

    public void Confirmar(FacturaId facturaId)
    {
        // C23 (S22): solo se confirma un contrato pendiente, y una sola vez.
        if (Estado != EstadoContrato.PENDIENTE_CONFIRMACION)
            throw new DomainException(ContratoErrors.NoConfirmable());

        FacturaId = facturaId;
        Estado = EstadoContrato.ACTIVO;
        AddDomainEvent(new ContratoConfirmado(ContratoId, PacienteId, Servicio.Tipo, facturaId));
    }

    public void Anular(MotivoAnulacion motivo, string descripcion)
    {
        // C23 (S22): la compensación solo aplica mientras la saga está abierta.
        if (Estado != EstadoContrato.PENDIENTE_CONFIRMACION)
            throw new DomainException(ContratoErrors.NoAnulable());

        Estado = EstadoContrato.ANULADO;
        AddDomainEvent(new ContratoAnulado(ContratoId, PacienteId, Servicio.Tipo, motivo, descripcion));
    }

    public void RegistrarPago(Pago pago)
    {
        // C14 (RN-20): solo se registra un pago sobre un contrato ACTIVO.
        if (Estado != EstadoContrato.ACTIVO)
            throw new DomainException(ContratoErrors.EstadoInvalido());

        // C13 (RN-18): el pago es único; el monto exacto lo valida Application (§6.1).
        if (Pago is not null)
            throw new DomainException(ContratoErrors.PagoYaRegistrado());

        Pago = pago.Clonar();
        AddDomainEvent(new PagoRegistrado(ContratoId, Pago));
    }

    public void Cancelar()
    {
        // C14 (RN-20): CANCELADO es terminal, solo se llega desde ACTIVO.
        if (Estado != EstadoContrato.ACTIVO)
            throw new DomainException(ContratoErrors.NoCancelable());

        Estado = EstadoContrato.CANCELADO;
        // Un contrato ACTIVO siempre tiene su factura (C5, C23).
        AddDomainEvent(new ContratoCancelado(ContratoId, FacturaId!));
    }

    public void Completar(DateOnly hoy)
    {
        // C12 (RN-20, S16): solo si estaba ACTIVO y la vigencia ya terminó. Lo
        // invoca el proceso diario (y, como red de seguridad, la recontratación).
        if (Estado != EstadoContrato.ACTIVO || hoy <= Vigencia.FechaFin)
            throw new DomainException(ContratoErrors.NoCompletable());

        Estado = EstadoContrato.COMPLETADO;
        AddDomainEvent(new ContratoCompletado(ContratoId, PacienteId, Servicio.Tipo, Vigencia.FechaFin));
    }

    public EstadoContrato EstadoDerivado(DateOnly hoy)
    {
        // Solo ACTIVO se deriva por fecha; los demás estados se leen tal cual.
        if (Estado != EstadoContrato.ACTIVO)
            return Estado;

        return hoy > Vigencia.FechaFin ? EstadoContrato.COMPLETADO : EstadoContrato.ACTIVO;
    }

    public bool EstaVigente(DateOnly hoy) => Estado == EstadoContrato.ACTIVO && Vigencia.EstaVigenteEn(hoy);

    public bool EsCatering() => Servicio.Tipo == TipoServicio.CATERING;
}
