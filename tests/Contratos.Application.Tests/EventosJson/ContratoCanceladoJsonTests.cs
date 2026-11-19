using System.Text.Json;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.EventosJson;

public class ContratoCanceladoJsonTests
{
    // Event catalog (ESTADO-IMPLEMENTACION.md §5), contrato.cancelado, published (K4, INC-11):
    // contratoId, pacienteId, tipoServicio, facturaId, fechaCancelacion, motivo? in camelCase.
    [Fact]
    public void Serializa_los_seis_campos_del_catalogo()
    {
        // Arrange
        var evento = new ContratoCanceladoIntegrationEvent(
            Guid.Parse("0b1c2d3e-4f50-4a61-8b72-c3d4e5f60718"),
            Guid.Parse("1a2b3c4d-5e6f-4a70-8b91-a2b3c4d5e6f8"),
            TipoServicio.CATERING,
            Guid.Parse("2c3d4e5f-6071-4b82-9ca3-d4e5f6071829"),
            new DateOnly(2026, 9, 10),
            "Cambio de ciudad");

        // Act
        using var documento = JsonDocument.Parse(JsonSerializer.Serialize(evento, JsonTestOptions.Options));
        var raiz = documento.RootElement;

        // Assert
        Assert.Equal(6, raiz.EnumerateObject().Count());
        Assert.Equal(evento.ContratoId, raiz.GetProperty("contratoId").GetGuid());
        Assert.Equal(evento.PacienteId, raiz.GetProperty("pacienteId").GetGuid());
        Assert.Equal("CATERING", raiz.GetProperty("tipoServicio").GetString());
        Assert.Equal(evento.FacturaId, raiz.GetProperty("facturaId").GetGuid());
        Assert.Equal("2026-09-10", raiz.GetProperty("fechaCancelacion").GetString());
        Assert.Equal("Cambio de ciudad", raiz.GetProperty("motivo").GetString());
    }

    [Fact]
    public void Serializa_motivo_presente_con_valor_null_cuando_no_hay_motivo()
    {
        // Arrange
        var evento = new ContratoCanceladoIntegrationEvent(
            Guid.Parse("0b1c2d3e-4f50-4a61-8b72-c3d4e5f60718"),
            Guid.Parse("1a2b3c4d-5e6f-4a70-8b91-a2b3c4d5e6f8"),
            TipoServicio.ASESORAMIENTO,
            Guid.Parse("2c3d4e5f-6071-4b82-9ca3-d4e5f6071829"),
            new DateOnly(2026, 9, 10),
            null);

        // Act
        using var documento = JsonDocument.Parse(JsonSerializer.Serialize(evento, JsonTestOptions.Options));

        // Assert: the optional field exists with null, it does not disappear (M7)
        Assert.Equal(JsonValueKind.Null, documento.RootElement.GetProperty("motivo").ValueKind);
    }
}
