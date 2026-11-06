using Contratos.Application.Configuration;
using Contratos.Application.Saga.AnularContratosSinRespuesta;
using Contratos.Application.Tests.Fakes;
using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Saga;

// S22: el job anula con TIMEOUT los pendientes que no recibieron respuesta en el plazo.
[Trait("Capa", "Unit")]
public class AnularContratosSinRespuestaCommandHandlerTests
{
    private static readonly DateOnly Hoy = new(2026, 3, 10);

    private readonly FakeContratoRepository _contratos = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly RelojFijo _reloj = new();

    private AnularContratosSinRespuestaCommandHandler Handler(int timeoutMinutos = 10) =>
        new(_contratos, _unitOfWork, _reloj, new SagaOptions { TimeoutMinutos = timeoutMinutos });

    [Fact]
    public async Task Handle_PendienteCreadoHaceMasDelPlazo_LoAnulaPorTimeout()
    {
        var vencido = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        _contratos.Agregar(vencido, creadoEn: _reloj.Ahora.AddMinutes(-11));

        var anulados = await Handler().Handle(new AnularContratosSinRespuestaCommand(), CancellationToken.None);

        Assert.Equal(1, anulados);
        Assert.Equal(EstadoContrato.ANULADO, vencido.Estado);
        var evento = Assert.Single(vencido.DomainEvents.OfType<ContratoAnulado>());
        Assert.Equal(MotivoAnulacion.TIMEOUT, evento.Motivo);
        Assert.Equal(1, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_PendienteDentroDelPlazo_NoLoToca()
    {
        var reciente = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        _contratos.Agregar(reciente, creadoEn: _reloj.Ahora.AddMinutes(-9));

        var anulados = await Handler().Handle(new AnularContratosSinRespuestaCommand(), CancellationToken.None);

        Assert.Equal(0, anulados);
        Assert.Equal(EstadoContrato.PENDIENTE_CONFIRMACION, reciente.Estado);
        Assert.Equal(0, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_PlazoConfigurable_UsaElValorDeSagaOptions()
    {
        var contrato = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        _contratos.Agregar(contrato, creadoEn: _reloj.Ahora.AddMinutes(-20));

        var anulados = await Handler(timeoutMinutos: 30).Handle(new AnularContratosSinRespuestaCommand(), CancellationToken.None);

        Assert.Equal(0, anulados);
        Assert.Equal(EstadoContrato.PENDIENTE_CONFIRMACION, contrato.Estado);
    }
}
