using Contratos.Application.Contratos.CompletarContratosVencidos;
using Contratos.Application.Tests.Fakes;
using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Tareas;

// S16: el proceso diario completa los contratos ACTIVO cuya vigencia ya terminó.
[Trait("Capa", "Unit")]
public class CompletarContratosVencidosCommandHandlerTests
{
    private readonly FakeContratoRepository _contratos = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly CompletarContratosVencidosCommandHandler _handler;

    public CompletarContratosVencidosCommandHandlerTests()
    {
        // Hoy es 2026-03-10 en La Paz.
        _handler = new CompletarContratosVencidosCommandHandler(_contratos, _unitOfWork, new RelojFijo());
    }

    [Fact]
    public async Task Handle_ContratoCuyaVigenciaTerminoAyer_LoCompletaYEmiteContratoCompletado()
    {
        // Del 2026-02-23 al 2026-03-09: terminó ayer.
        var vencido = ContratosDePrueba.CateringActivo(Guid.NewGuid(), new DateOnly(2026, 2, 23), 15);
        _contratos.Agregar(vencido);

        var completados = await _handler.Handle(new CompletarContratosVencidosCommand(), CancellationToken.None);

        Assert.Equal(1, completados);
        Assert.Equal(EstadoContrato.COMPLETADO, vencido.Estado);
        Assert.Single(vencido.DomainEvents.OfType<ContratoCompletado>());
        Assert.Equal(1, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_ContratoQueTerminaHoy_SigueActivo()
    {
        // Del 2026-02-24 al 2026-03-10: hoy es su último día (C17, borde incluido).
        var vigente = ContratosDePrueba.CateringActivo(Guid.NewGuid(), new DateOnly(2026, 2, 24), 15);
        _contratos.Agregar(vigente);

        var completados = await _handler.Handle(new CompletarContratosVencidosCommand(), CancellationToken.None);

        Assert.Equal(0, completados);
        Assert.Equal(EstadoContrato.ACTIVO, vigente.Estado);
        Assert.Equal(0, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_PendienteVencido_NoSeCompleta()
    {
        var pendiente = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), new DateOnly(2026, 1, 1), 15);
        _contratos.Agregar(pendiente);

        var completados = await _handler.Handle(new CompletarContratosVencidosCommand(), CancellationToken.None);

        Assert.Equal(0, completados);
        Assert.Equal(EstadoContrato.PENDIENTE_CONFIRMACION, pendiente.Estado);
    }
}
