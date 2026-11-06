using Contratos.Application.Configuration;
using Contratos.Application.Saga.ConfirmarContratoCatering;
using Contratos.Application.Tests.Fakes;
using Contratos.Domain.Contratos;
using Contratos.Domain.Facturas;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Saga;

// S22: calendario.creado confirma el contrato y emite la factura en el mismo commit.
[Trait("Capa", "Unit")]
public class ConfirmarContratoCateringCommandHandlerTests
{
    private static readonly DateOnly Hoy = new(2026, 3, 10);

    private readonly FakeContratoRepository _contratos = new();
    private readonly FakeFacturaRepository _facturas = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly ConfirmarContratoCateringCommandHandler _handler;

    public ConfirmarContratoCateringCommandHandlerTests()
    {
        _handler = new ConfirmarContratoCateringCommandHandler(
            _contratos, _facturas, new FacturacionOptions { PorcentajeImpuesto = 13m }, _unitOfWork, new RelojFijo());
    }

    [Fact]
    public async Task Handle_ContratoPendiente_LoActivaYEmiteLaFacturaConElPrecioCongelado()
    {
        var contrato = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy.AddDays(2), precio: 1000m);
        _contratos.Agregar(contrato);

        await _handler.Handle(new ConfirmarContratoCateringCommand(contrato.Id), CancellationToken.None);

        Assert.Equal(EstadoContrato.ACTIVO, contrato.Estado);
        var factura = Assert.Single(_facturas.Facturas);
        Assert.Equal(contrato.FacturaId, factura.FacturaId);
        Assert.Equal(OrigenFactura.CONTRATACION, factura.Origen);
        Assert.Equal(contrato.Id, factura.ReferenciaId);
        Assert.Equal(contrato.PacienteId, factura.PacienteId);
        Assert.Equal(1000m, factura.Subtotal.Monto);
        Assert.Equal(1130m, factura.Total.Monto);
        Assert.Equal(Hoy, factura.Fecha);
        Assert.Contains(factura.DomainEvents, ev => ev is FacturaEmitida);
        Assert.Contains(contrato.DomainEvents, ev => ev is ContratoConfirmado);
        Assert.Equal(1, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_ContratoYaActivo_NoTieneEfecto()
    {
        var contrato = ContratosDePrueba.CateringActivo(Guid.NewGuid(), Hoy);
        _contratos.Agregar(contrato);
        var facturaOriginal = contrato.FacturaId;

        await _handler.Handle(new ConfirmarContratoCateringCommand(contrato.Id), CancellationToken.None);

        Assert.Equal(facturaOriginal, contrato.FacturaId);
        Assert.Empty(_facturas.Facturas);
        Assert.Equal(0, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_ContratoAnuladoPorTimeout_NoLoReviveNiFactura()
    {
        var contrato = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        contrato.Anular(MotivoAnulacion.TIMEOUT, "Sin respuesta");
        _contratos.Agregar(contrato);

        await _handler.Handle(new ConfirmarContratoCateringCommand(contrato.Id), CancellationToken.None);

        Assert.Equal(EstadoContrato.ANULADO, contrato.Estado);
        Assert.Empty(_facturas.Facturas);
        Assert.Equal(0, _unitOfWork.Commits);
    }

    [Fact]
    public async Task Handle_ContratoDesconocido_NoTieneEfecto()
    {
        await _handler.Handle(new ConfirmarContratoCateringCommand(Guid.NewGuid()), CancellationToken.None);

        Assert.Empty(_facturas.Facturas);
        Assert.Equal(0, _unitOfWork.Commits);
    }
}
