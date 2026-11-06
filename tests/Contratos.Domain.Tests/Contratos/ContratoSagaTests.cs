using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;
using Joseco.DDD.Core.Results;

namespace Contratos.Domain.Tests.Contratos;

// S22 (saga de contratación de catering) y S16 (C4 vive en el agregado).
[Trait("Capa", "Unit")]
public class ContratoSagaTests
{
    private static readonly DateOnly Hoy = new(2026, 3, 1);

    private static Servicio Catering() =>
        Servicio.Crear(TipoServicio.CATERING, "Catering", Money.Crear(1500m, "BOB"));

    private static Contrato ContratarCatering(int duracionDias = 15) =>
        Contrato.ContratarCatering(
            ContratoId.New(),
            PacienteId.From(Guid.NewGuid()),
            Catering(),
            Vigencia.Desde(Hoy.AddDays(2), duracionDias),
            Hoy);

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    public void ContratarCatering_ConDuracionValida_NacePendienteSinFactura(int dias)
    {
        var contrato = ContratarCatering(dias);

        Assert.Equal(EstadoContrato.PENDIENTE_CONFIRMACION, contrato.Estado);
        Assert.Null(contrato.FacturaId);
        Assert.Equal(Hoy, contrato.FechaContratacion);
        Assert.Contains(contrato.DomainEvents, e => e is ServicioContratado);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(14)]
    [InlineData(20)]
    [InlineData(31)]
    public void ContratarCatering_ConDuracionDistintaDe15o30_FallaConC4(int dias)
    {
        var ex = Assert.Throws<DomainException>(() => ContratarCatering(dias));

        Assert.Equal("C4_DURACION_INVALIDA", ex.Error.Code);
        Assert.Equal(ErrorType.Validation, ex.Error.Type);
    }

    [Fact]
    public void ContratarCatering_ConServicioQueNoEsCatering_FallaConC23()
    {
        var asesoramiento = Servicio.Crear(TipoServicio.ASESORAMIENTO, "Asesoramiento", Money.Crear(200m, "BOB"));

        var ex = Assert.Throws<DomainException>(() => Contrato.ContratarCatering(
            ContratoId.New(), PacienteId.From(Guid.NewGuid()), asesoramiento, Vigencia.Desde(Hoy, 15), Hoy));

        Assert.Equal("C23_SERVICIO_NO_ES_CATERING", ex.Error.Code);
        Assert.Equal(ErrorType.Validation, ex.Error.Type);
    }

    [Fact]
    public void Contratar_ConServicioCatering_FallaConC23PorqueRequiereConfirmacion()
    {
        var ex = Assert.Throws<DomainException>(() => Contrato.Contratar(
            ContratoId.New(), PacienteId.From(Guid.NewGuid()), Catering(), Vigencia.Desde(Hoy, 15), FacturaId.New(), Hoy));

        Assert.Equal("C23_CATERING_REQUIERE_CONFIRMACION", ex.Error.Code);
        Assert.Equal(ErrorType.Validation, ex.Error.Type);
    }

    [Fact]
    public void Contratar_Asesoramiento_NaceActivoConFacturaYFechaDeHoy()
    {
        var facturaId = FacturaId.New();
        var asesoramiento = Servicio.Crear(TipoServicio.ASESORAMIENTO, "Asesoramiento", Money.Crear(200m, "BOB"));

        var contrato = Contrato.Contratar(
            ContratoId.New(), PacienteId.From(Guid.NewGuid()), asesoramiento, Vigencia.Desde(Hoy, 1), facturaId, Hoy);

        Assert.Equal(EstadoContrato.ACTIVO, contrato.Estado);
        Assert.Equal(facturaId, contrato.FacturaId);
        Assert.Equal(Hoy, contrato.FechaContratacion);
    }

    [Fact]
    public void Confirmar_ContratoPendiente_PasaAActivoConFacturaYEmiteContratoConfirmado()
    {
        var contrato = ContratarCatering();
        contrato.ClearDomainEvents();
        var facturaId = FacturaId.New();

        contrato.Confirmar(facturaId);

        Assert.Equal(EstadoContrato.ACTIVO, contrato.Estado);
        Assert.Equal(facturaId, contrato.FacturaId);
        var evento = Assert.IsType<ContratoConfirmado>(Assert.Single(contrato.DomainEvents));
        Assert.Equal(contrato.ContratoId, evento.ContratoId);
        Assert.Equal(facturaId, evento.FacturaId);
    }

    [Fact]
    public void Confirmar_ContratoYaActivo_FallaConC23NoConfirmable()
    {
        var contrato = ContratarCatering();
        contrato.Confirmar(FacturaId.New());

        var ex = Assert.Throws<DomainException>(() => contrato.Confirmar(FacturaId.New()));

        Assert.Equal("C23_CONTRATO_NO_CONFIRMABLE", ex.Error.Code);
        Assert.Equal(ErrorType.Conflict, ex.Error.Type);
    }

    [Fact]
    public void Confirmar_ContratoAnulado_FallaConC23NoConfirmable()
    {
        var contrato = ContratarCatering();
        contrato.Anular(MotivoAnulacion.TIMEOUT, "Sin respuesta de catering");

        var ex = Assert.Throws<DomainException>(() => contrato.Confirmar(FacturaId.New()));

        Assert.Equal("C23_CONTRATO_NO_CONFIRMABLE", ex.Error.Code);
    }

    [Theory]
    [InlineData(MotivoAnulacion.CALENDARIO_RECHAZADO)]
    [InlineData(MotivoAnulacion.TIMEOUT)]
    public void Anular_ContratoPendiente_PasaAAnuladoYEmiteContratoAnulado(MotivoAnulacion motivo)
    {
        var contrato = ContratarCatering();
        contrato.ClearDomainEvents();

        contrato.Anular(motivo, "detalle");

        Assert.Equal(EstadoContrato.ANULADO, contrato.Estado);
        Assert.Null(contrato.FacturaId);
        var evento = Assert.IsType<ContratoAnulado>(Assert.Single(contrato.DomainEvents));
        Assert.Equal(motivo, evento.Motivo);
        Assert.Equal("detalle", evento.Descripcion);
        Assert.Equal(TipoServicio.CATERING, evento.TipoServicio);
    }

    [Fact]
    public void Anular_ContratoActivo_FallaConC23NoAnulable()
    {
        var contrato = ContratarCatering();
        contrato.Confirmar(FacturaId.New());

        var ex = Assert.Throws<DomainException>(() => contrato.Anular(MotivoAnulacion.TIMEOUT, "tarde"));

        Assert.Equal("C23_CONTRATO_NO_ANULABLE", ex.Error.Code);
        Assert.Equal(ErrorType.Conflict, ex.Error.Type);
    }

    [Fact]
    public void Cancelar_ContratoPendiente_FallaConNoCancelable()
    {
        var contrato = ContratarCatering();

        var ex = Assert.Throws<DomainException>(contrato.Cancelar);

        Assert.Equal("C14_CONTRATO_NO_CANCELABLE", ex.Error.Code);
    }

    [Fact]
    public void Completar_ContratoPendienteVencido_FallaConNoCompletable()
    {
        var contrato = ContratarCatering();

        var ex = Assert.Throws<DomainException>(() => contrato.Completar(Hoy.AddDays(60)));

        Assert.Equal("C12_CONTRATO_NO_COMPLETABLE", ex.Error.Code);
    }

    [Fact]
    public void EstadoDerivado_PendienteYAnulado_NoSeDerivanPorFecha()
    {
        var pendiente = ContratarCatering();
        var anulado = ContratarCatering();
        anulado.Anular(MotivoAnulacion.CALENDARIO_RECHAZADO, "solapado");

        Assert.Equal(EstadoContrato.PENDIENTE_CONFIRMACION, pendiente.EstadoDerivado(Hoy.AddDays(60)));
        Assert.Equal(EstadoContrato.ANULADO, anulado.EstadoDerivado(Hoy.AddDays(60)));
    }

    [Fact]
    public void EstaVigente_ContratoPendiente_DevuelveFalso()
    {
        var contrato = ContratarCatering();

        Assert.False(contrato.EstaVigente(Hoy.AddDays(3)));
    }
}
