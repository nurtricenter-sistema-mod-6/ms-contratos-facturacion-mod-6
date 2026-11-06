using Contratos.Application.Saga.AnularContratoCatering;
using Contratos.Application.Tests.Fakes;
using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Saga;

// S22: calendario.rechazado compensa: el contrato pendiente pasa a ANULADO.
[Trait("Capa", "Unit")]
public class AnularContratoCateringCommandHandlerTests
{
    private static readonly DateOnly Hoy = new(2026, 3, 10);

    private readonly FakeContratoRepository _contratos = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly AnularContratoCateringCommandHandler _handler;

    public AnularContratoCateringCommandHandlerTests()
    {
        _handler = new AnularContratoCateringCommandHandler(_contratos, _unitOfWork);
    }

    [Fact]
    public async Task Handle_ContratoPendiente_LoAnulaConElMotivoRecibido()
    {
        var contrato = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        contrato.ClearDomainEvents();
        _contratos.Agregar(contrato);

        await _handler.Handle(
            new AnularContratoCateringCommand(contrato.Id, MotivoAnulacion.CALENDARIO_RECHAZADO, "Calendario solapado"),
            CancellationToken.None);

        Assert.Equal(EstadoContrato.ANULADO, contrato.Estado);
        var evento = Assert.IsType<ContratoAnulado>(Assert.Single(contrato.DomainEvents));
        Assert.Equal(MotivoAnulacion.CALENDARIO_RECHAZADO, evento.Motivo);
        Assert.Equal("Calendario solapado", evento.Descripcion);
        Assert.Equal(1, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_ContratoYaActivo_NoTieneEfecto()
    {
        var contrato = ContratosDePrueba.CateringActivo(Guid.NewGuid(), Hoy);
        _contratos.Agregar(contrato);

        await _handler.Handle(
            new AnularContratoCateringCommand(contrato.Id, MotivoAnulacion.CALENDARIO_RECHAZADO, "tarde"),
            CancellationToken.None);

        Assert.Equal(EstadoContrato.ACTIVO, contrato.Estado);
        Assert.Equal(0, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_ContratoDesconocido_NoTieneEfecto()
    {
        await _handler.Handle(
            new AnularContratoCateringCommand(Guid.NewGuid(), MotivoAnulacion.CALENDARIO_RECHAZADO, "x"),
            CancellationToken.None);

        Assert.Equal(0, _unitOfWork.Commits);
    }
}
