using Contratos.Infrastructure.Correlacion;

namespace Contratos.IntegrationTests.Correlacion;

// H3: el contexto de correlación (AsyncLocal) que comparten la petición, el consumidor y el job.
[Trait("Capa", "Unit")]
[Trait("Flujo", "F12-Correlacion")]
public sealed class ContextoDeCorrelacionTests
{
    [Fact]
    public void Establecer_AlLiberar_RestauraElValorAnterior()
    {
        using var externo = ContextoDeCorrelacion.Establecer("externo");

        using (ContextoDeCorrelacion.Establecer("interno"))
            Assert.Equal("interno", ContextoDeCorrelacion.Actual);

        Assert.Equal("externo", ContextoDeCorrelacion.Actual);
    }

    [Theory]
    [InlineData("abc-123_X.y")]
    [InlineData("a")]
    public void EsValido_ConCaracteresPermitidosYHasta64_EsVerdadero(string valor)
    {
        Assert.True(ContextoDeCorrelacion.EsValido(valor));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("con espacios")]
    [InlineData("acentuado-é")]
    public void EsValido_VacioOConCaracteresNoPermitidos_EsFalso(string? valor)
    {
        Assert.False(ContextoDeCorrelacion.EsValido(valor));
    }

    [Fact]
    public void EsValido_ConMasDe64Caracteres_EsFalso()
    {
        Assert.False(ContextoDeCorrelacion.EsValido(new string('a', 65)));
    }

    [Fact]
    public void Nuevo_DevuelveUnGuidDe32HexadecimalesValido()
    {
        var id = ContextoDeCorrelacion.Nuevo();

        Assert.Matches("^[0-9a-f]{32}$", id);
        Assert.True(ContextoDeCorrelacion.EsValido(id));
    }

    [Fact]
    public void ValidoONuevo_ConValorInvalido_DevuelveUnoNuevo()
    {
        var id = ContextoDeCorrelacion.ValidoONuevo("con espacios");

        Assert.NotEqual("con espacios", id);
        Assert.True(ContextoDeCorrelacion.EsValido(id));
    }
}
