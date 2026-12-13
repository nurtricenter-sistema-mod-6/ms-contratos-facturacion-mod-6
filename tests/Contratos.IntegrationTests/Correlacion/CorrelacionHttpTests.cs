using System.Net;
using Contratos.IntegrationTests.Setup;

namespace Contratos.IntegrationTests.Correlacion;

// H3 (2): toda respuesta trae X-Correlation-Id con el valor efectivo, también los errores.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F12-Correlacion")]
public sealed class CorrelacionHttpTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private const string Cabecera = "X-Correlation-Id";
    private const string Patron = "^[A-Za-z0-9._-]{1,64}$";

    private static string? Leer(HttpResponseMessage respuesta) =>
        respuesta.Headers.TryGetValues(Cabecera, out var valores) ? valores.Single() : null;

    private async Task<HttpResponseMessage> GetServiciosAsync(string? correlationId, bool autenticado = true)
    {
        var client = factory.CreateClient();
        if (!autenticado)
            client.DefaultRequestHeaders.Authorization = null;
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "/api/servicios");
        if (correlationId is not null)
            peticion.Headers.TryAddWithoutValidation(Cabecera, correlationId);
        return await client.SendAsync(peticion);
    }

    [Fact]
    public async Task ConIdValido_LaRespuestaDevuelveElMismoId()
    {
        var respuesta = await GetServiciosAsync("prueba-correlacion.1");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("prueba-correlacion.1", Leer(respuesta));
    }

    [Fact]
    public async Task SinId_LaRespuestaTraeUnoNuevoValido()
    {
        var respuesta = await GetServiciosAsync(null);

        Assert.Matches(Patron, Leer(respuesta) ?? "");
    }

    [Theory]
    [InlineData("con espacios")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 65
    public async Task ConIdInvalido_SeReemplazaPorUnoValido(string invalido)
    {
        var respuesta = await GetServiciosAsync(invalido);

        var efectivo = Leer(respuesta);
        Assert.NotEqual(invalido, efectivo);
        Assert.Matches(Patron, efectivo ?? "");
    }

    [Fact]
    public async Task RespuestaDeError401_TambienTraeElId()
    {
        var respuesta = await GetServiciosAsync("error-401", autenticado: false);

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        Assert.Equal("error-401", Leer(respuesta));
    }
}
