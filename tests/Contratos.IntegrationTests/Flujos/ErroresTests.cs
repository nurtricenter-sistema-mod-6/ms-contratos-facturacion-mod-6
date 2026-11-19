using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Contratos.IntegrationTests.Setup;

namespace Contratos.IntegrationTests.Flujos;

// S19 (REGLAS-MINIMAS D2): ninguna entrada del cliente produce un 500 y todo
// error responde {codigo, mensaje}. S27 (D2.1): los casos genéricos usan el
// código y el mensaje del catálogo común; 404 solo para un path inexistente.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F6-Errores")]
public sealed class ErroresTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static async Task<string> AfirmarErrorAsync(HttpResponseMessage respuesta, HttpStatusCode esperado, string codigo)
    {
        Assert.Equal(esperado, respuesta.StatusCode);
        Assert.Equal("application/json", respuesta.Content.Headers.ContentType?.MediaType);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(codigo, cuerpo.GetProperty("codigo").GetString());
        var mensaje = cuerpo.GetProperty("mensaje").GetString();
        Assert.False(string.IsNullOrWhiteSpace(mensaje));
        return mensaje!;
    }

    [Fact]
    public async Task JsonMalFormado_Devuelve400SolicitudInvalida()
    {
        var contenido = new StringContent("{\"pacienteId\":", Encoding.UTF8, "application/json");

        var respuesta = await _client.PostAsync("/api/contratos", contenido);

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
    }

    [Fact]
    public async Task TipoDeServicioDesconocido_Devuelve400SolicitudInvalidaConElCampo()
    {
        var respuesta = await _client.PostAsJsonAsync("/api/contratos", new { pacienteId = Guid.NewGuid(), tipoServicio = "SPA" });

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
        Assert.Equal("El campo 'tipoServicio' no tiene un valor válido.", mensaje);
    }

    // INC-33: desde y hasta son obligatorios; sin ellos no se lista con DateOnly.MinValue.
    [Fact]
    public async Task ListarContratosSinDesde_Devuelve400SolicitudInvalidaConElCampo()
    {
        var respuesta = await _client.GetAsync("/api/contratos?hasta=2026-03-31");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
        Assert.Equal("El campo 'desde' no tiene un valor válido.", mensaje);
    }

    [Fact]
    public async Task ListarContratosSinHasta_Devuelve400SolicitudInvalidaConElCampo()
    {
        var respuesta = await _client.GetAsync("/api/contratos?desde=2026-03-01");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
        Assert.Equal("El campo 'hasta' no tiene un valor válido.", mensaje);
    }

    [Fact]
    public async Task ListarContratosConFechaMalFormada_Devuelve400SolicitudInvalidaConElCampo()
    {
        var respuesta = await _client.GetAsync("/api/contratos?desde=no-es-fecha&hasta=2026-03-31");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SOLICITUD_INVALIDA");
        Assert.Equal("El campo 'desde' no tiene un valor válido.", mensaje);
    }

    [Fact]
    public async Task IdDeRutaQueNoEsGuid_Devuelve400IdInvalido()
    {
        var respuesta = await _client.GetAsync("/api/contratos/no-es-un-guid");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "ID_INVALIDO");
        Assert.Equal("El identificador 'id' no tiene un formato válido.", mensaje);
    }

    [Fact]
    public async Task IdVacioEnElCuerpo_Devuelve400IdInvalido()
    {
        var respuesta = await _client.PostAsJsonAsync("/api/contratos", new { pacienteId = Guid.Empty, tipoServicio = "ASESORAMIENTO" });

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "ID_INVALIDO");
        Assert.Equal("El identificador 'pacienteId' no tiene un formato válido.", mensaje);
    }

    [Fact]
    public async Task ContratoInexistente_Devuelve400ContratoNoEncontrado()
    {
        var respuesta = await _client.GetAsync($"/api/contratos/{Guid.NewGuid()}");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "CONTRATO_NO_ENCONTRADO");
    }

    [Fact]
    public async Task ServicioInexistente_Devuelve400ServicioNoEncontrado()
    {
        var respuesta = await _client.PutAsJsonAsync($"/api/servicios/{Guid.NewGuid()}/precio", new { precio = 10m, moneda = "BOB" });

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "SERVICIO_NO_ENCONTRADO");
    }

    [Fact]
    public async Task ControlInexistente_Devuelve400ControlNoEncontrado()
    {
        var respuesta = await _client.PostAsync($"/api/controles/{Guid.NewGuid()}/pago", null);

        await AfirmarErrorAsync(respuesta, HttpStatusCode.BadRequest, "CONTROL_NO_ENCONTRADO");
    }

    [Fact]
    public async Task PathInexistente_Devuelve404RecursoNoEncontrado()
    {
        var respuesta = await _client.GetAsync("/api/no-existe");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.NotFound, "RECURSO_NO_ENCONTRADO");
        Assert.Equal("El recurso solicitado no existe.", mensaje);
    }

    [Fact]
    public async Task MetodoNoPermitido_Devuelve405MetodoNoPermitido()
    {
        var respuesta = await _client.PatchAsync("/api/contratos", JsonContent.Create(new { }));

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.MethodNotAllowed, "METODO_NO_PERMITIDO");
        Assert.Equal("El método HTTP no está permitido en este recurso.", mensaje);
    }

    [Fact]
    public async Task ContentTypeNoSoportado_Devuelve415TipoDeContenidoNoSoportado()
    {
        var contenido = new StringContent("pacienteId=1", Encoding.UTF8, "text/plain");

        var respuesta = await _client.PostAsync("/api/contratos", contenido);

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.UnsupportedMediaType, "TIPO_DE_CONTENIDO_NO_SOPORTADO");
        Assert.Equal("El tipo de contenido de la solicitud no está soportado.", mensaje);
    }

    [Fact]
    public async Task SinToken_Devuelve401NoAutenticado()
    {
        var anonimo = factory.CreateClient();
        anonimo.DefaultRequestHeaders.Authorization = null;

        var respuesta = await anonimo.GetAsync($"/api/contratos/{Guid.NewGuid()}");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.Unauthorized, "NO_AUTENTICADO");
        Assert.Equal("Se requiere un token válido emitido por el API Gateway.", mensaje);
    }

    [Fact]
    public async Task RolInsuficiente_Devuelve403AccesoDenegado()
    {
        var paciente = factory.CreateClient();
        paciente.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ContratosWebApplicationFactory.Token("paciente"));

        var respuesta = await paciente.GetAsync($"/api/contratos/{Guid.NewGuid()}");

        var mensaje = await AfirmarErrorAsync(respuesta, HttpStatusCode.Forbidden, "ACCESO_DENEGADO");
        Assert.Equal("No tiene permiso para realizar esta operación.", mensaje);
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
