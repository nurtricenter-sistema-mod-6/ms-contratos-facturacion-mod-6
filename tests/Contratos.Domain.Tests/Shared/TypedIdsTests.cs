using Contratos.Domain.Shared;
using Joseco.DDD.Core.Results;

namespace Contratos.Domain.Tests.Shared;

public class TypedIdsTests
{
    // S27 (REGLAS-MINIMAS D2.1): un id vacío es ID_INVALIDO con el mensaje del catálogo genérico.
    private static void AsertarFallaConIdVacio(Action accion, string campo)
    {
        var ex = Assert.Throws<DomainException>(accion);

        Assert.Equal("ID_INVALIDO", ex.Error.Code);
        Assert.Equal($"El identificador '{campo}' no tiene un formato válido.", ex.Error.Description);
        Assert.Equal(ErrorType.Validation, ex.Error.Type);
    }

    [Fact]
    public void ServicioCatalogoId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => ServicioCatalogoId.From(Guid.Empty), "servicioId");

    [Fact]
    public void ContratoId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => ContratoId.From(Guid.Empty), "contratoId");

    [Fact]
    public void FacturaId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => FacturaId.From(Guid.Empty), "facturaId");

    [Fact]
    public void LineaFacturaId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => LineaFacturaId.From(Guid.Empty), "lineaFacturaId");

    [Fact]
    public void ControlId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => ControlId.From(Guid.Empty), "controlId");

    [Fact]
    public void PacienteId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => PacienteId.From(Guid.Empty), "pacienteId");

    [Fact]
    public void EvaluacionId_From_ConGuidVacio_Falla() =>
        AsertarFallaConIdVacio(() => EvaluacionId.From(Guid.Empty), "evaluacionId");

    [Fact]
    public void New_ProduceUnIdNoVacio()
    {
        Assert.NotEqual(Guid.Empty, ServicioCatalogoId.New().Value);
        Assert.NotEqual(Guid.Empty, ContratoId.New().Value);
        Assert.NotEqual(Guid.Empty, FacturaId.New().Value);
        Assert.NotEqual(Guid.Empty, LineaFacturaId.New().Value);
        Assert.NotEqual(Guid.Empty, ControlId.New().Value);
    }
}
