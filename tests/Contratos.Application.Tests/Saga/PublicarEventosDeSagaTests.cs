using System.Text.Json;
using Contratos.Application.EventHandlers;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Application.Tests.EventosJson;
using Contratos.Application.Tests.Fakes;
using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Saga;

// S22: contrato.confirmado y contrato.anulado con los campos del catálogo
// (ESTADO-IMPLEMENTACION.md §5.1), en camelCase y con las fechas en UTC-4.
[Trait("Capa", "Unit")]
public class PublicarEventosDeSagaTests
{
    private static readonly DateOnly Hoy = new(2026, 3, 10);

    [Fact]
    public async Task ContratoConfirmado_PublicaLosCincoCamposDelCatalogo()
    {
        var publisher = new FakeIntegrationEventPublisher();
        var contrato = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        var facturaId = FacturaId.New();
        contrato.Confirmar(facturaId);
        var evento = Assert.Single(contrato.DomainEvents.OfType<ContratoConfirmado>());

        await new PublicarContratoConfirmadoHandler(publisher, new RelojFijo()).Handle(evento, CancellationToken.None);

        var publicado = Assert.IsType<ContratoConfirmadoIntegrationEvent>(Assert.Single(publisher.Publicados));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(publicado, JsonTestOptions.Options));
        var raiz = json.RootElement;
        Assert.Equal(5, raiz.EnumerateObject().Count());
        Assert.Equal(contrato.Id, raiz.GetProperty("contratoId").GetGuid());
        Assert.Equal(contrato.PacienteId.Value, raiz.GetProperty("pacienteId").GetGuid());
        Assert.Equal("CATERING", raiz.GetProperty("tipoServicio").GetString());
        Assert.Equal(facturaId.Value, raiz.GetProperty("facturaId").GetGuid());
        Assert.Equal("2026-03-10T12:00:00-04:00", raiz.GetProperty("fechaConfirmacion").GetString());
    }

    [Fact]
    public async Task ContratoAnulado_PublicaLosSeisCamposDelCatalogo()
    {
        var publisher = new FakeIntegrationEventPublisher();
        var contrato = ContratosDePrueba.CateringPendiente(Guid.NewGuid(), Hoy);
        contrato.Anular(MotivoAnulacion.CALENDARIO_RECHAZADO, "Calendario solapado");
        var evento = Assert.Single(contrato.DomainEvents.OfType<ContratoAnulado>());

        await new PublicarContratoAnuladoHandler(publisher, new RelojFijo()).Handle(evento, CancellationToken.None);

        var publicado = Assert.IsType<ContratoAnuladoIntegrationEvent>(Assert.Single(publisher.Publicados));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(publicado, JsonTestOptions.Options));
        var raiz = json.RootElement;
        Assert.Equal(6, raiz.EnumerateObject().Count());
        Assert.Equal(contrato.Id, raiz.GetProperty("contratoId").GetGuid());
        Assert.Equal(contrato.PacienteId.Value, raiz.GetProperty("pacienteId").GetGuid());
        Assert.Equal("CATERING", raiz.GetProperty("tipoServicio").GetString());
        Assert.Equal("CALENDARIO_RECHAZADO", raiz.GetProperty("motivoCodigo").GetString());
        Assert.Equal("Calendario solapado", raiz.GetProperty("motivo").GetString());
        Assert.Equal("2026-03-10T12:00:00-04:00", raiz.GetProperty("fechaAnulacion").GetString());
    }
}
