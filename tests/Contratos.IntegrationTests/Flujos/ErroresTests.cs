using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Contratos.IntegrationTests.Setup;

namespace Contratos.IntegrationTests.Flujos;

// S19 (REGLAS-MINIMAS D2): ninguna entrada del cliente produce un 500 y todo
// error responde {codigo, mensaje}.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F6-Errores")]
public sealed class ErroresTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static async Task AfirmarErrorAsync(HttpResponseMessage respuesta, HttpStatusCode esperado, string codigo)
    {
        Assert.Equal(esperado, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(codigo, cuerpo.GetProperty("codigo").GetString());
        Assert.False(string.IsNullOrWhiteSpace(cuerpo.GetProperty("mensaje").GetString()));
    }

    [Fact]
    public async Task JsonMalFormado_Devuelve400SolicitudInvalida()
    {
        var contenido = new StringContent("{\"pacienteId\":", Encoding.UTF8, "application/json");

        var respuesta = await _client.PostAsync("/api/contratos", contenido);

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
    }

    [Fact]
    public async Task TipoDeServicioDesconocido_Devuelve400SolicitudInvalida()
    {
        var respuesta = await _client.PostAsJsonAsync("/api/contratos", new { pacienteId = Guid.NewGuid(), tipoServicio = "SPA" });

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
    }

    [Fact]
    public async Task IdQueNoEsGuid_Devuelve400SolicitudInvalida()
    {
        var respuesta = await _client.GetAsync("/api/contratos/no-es-un-guid");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
    }

    [Fact]
    public async Task ContratoInexistente_Devuelve404ContratoNoEncontrado()
    {
        var respuesta = await _client.GetAsync($"/api/contratos/{Guid.NewGuid()}");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.NotFound, "CONTRATO_NO_ENCONTRADO");
    }

    [Fact]
    public async Task RutaInexistente_Devuelve404RecursoNoEncontrado()
    {
        var respuesta = await _client.GetAsync("/api/no-existe");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.NotFound, "RECURSO_NO_ENCONTRADO");
    }

    [Fact]
    public async Task SinToken_Devuelve401NoAutenticado()
    {
        var anonimo = factory.CreateClient();
        anonimo.DefaultRequestHeaders.Authorization = null;

        var respuesta = await anonimo.GetAsync($"/api/contratos/{Guid.NewGuid()}");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Unauthorized, "NO_AUTENTICADO");
    }

    [Fact]
    public async Task RolInsuficiente_Devuelve403AccesoDenegado()
    {
        var paciente = factory.CreateClient();
        paciente.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ContratosWebApplicationFactory.Token("paciente"));

        var respuesta = await paciente.GetAsync($"/api/contratos/{Guid.NewGuid()}");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Forbidden, "ACCESO_DENEGADO");
    }

    [Fact]
    public async Task PagarUnContratoPendiente_Devuelve409EstadoInvalido()
    {
        var (_, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));

        var respuesta = await _client.PostAsJsonAsync($"/api/contratos/{contratoId}/pago", new { monto = 1130m, moneda = "BOB" });

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Conflict, "C14_CONTRATO_ESTADO_INVALIDO");
    }

    [Fact]
    public async Task SegundoCateringMientrasElPrimeroEstaPendiente_Devuelve409C3()
    {
        var (pacienteId, _) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));

        var respuesta = await _client.PostAsJsonAsync("/api/contratos", new { pacienteId, tipoServicio = "CATERING" });

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Conflict, "C3_CATERING_YA_ACTIVO");
    }
}
