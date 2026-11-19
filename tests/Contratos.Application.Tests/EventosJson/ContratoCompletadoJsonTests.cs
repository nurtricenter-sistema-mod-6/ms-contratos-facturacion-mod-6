using System.Text.Json;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.EventosJson;

public class ContratoCompletadoJsonTests
{
    // Event catalog (ESTADO-IMPLEMENTACION.md §5), contrato.completado, published (K4, INC-11):
    // contratoId, pacienteId, tipoServicio, fechaFin in camelCase.
    [Fact]
    public void Serializa_los_cuatro_campos_del_catalogo()
    {
        // Arrange
        var evento = new ContratoCompletadoIntegrationEvent(
            Guid.Parse("0b1c2d3e-4f50-4a61-8b72-c3d4e5f60718"),
            Guid.Parse("1a2b3c4d-5e6f-4a70-8b91-a2b3c4d5e6f8"),
            TipoServicio.CATERING,
            new DateOnly(2026, 10, 6));

        // Act
        using var documento = JsonDocument.Parse(JsonSerializer.Serialize(evento, JsonTestOptions.Options));
        var raiz = documento.RootElement;

        // Assert
        Assert.Equal(4, raiz.EnumerateObject().Count());
        Assert.Equal(evento.ContratoId, raiz.GetProperty("contratoId").GetGuid());
        Assert.Equal(evento.PacienteId, raiz.GetProperty("pacienteId").GetGuid());
        Assert.Equal("CATERING", raiz.GetProperty("tipoServicio").GetString());
        Assert.Equal("2026-10-06", raiz.GetProperty("fechaFin").GetString());
    }
}
