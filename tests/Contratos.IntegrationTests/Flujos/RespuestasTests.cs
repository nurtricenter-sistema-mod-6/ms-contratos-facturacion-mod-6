using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Contratos.IntegrationTests.Setup;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace Contratos.IntegrationTests.Flujos;

// A5, H2 y S8: todo éxito es 200 con el recurso en JSON,
// /health responde un JSON único con la base y el broker, la autenticación es
// la política por defecto y un token con varios roles no tiene ninguno.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F9-Respuestas")]
public sealed class RespuestasTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static async Task<JsonElement> AfirmarOkAsync(HttpResponseMessage respuesta)
    {
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal("application/json", respuesta.Content.Headers.ContentType?.MediaType);
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>(Escenario.Json);
    }

    private async Task<JsonElement> CrearServicioAsync(string tipo, decimal precio) =>
        await AfirmarOkAsync(await _client.PostAsJsonAsync("/api/servicios",
            new { tipo, nombre = $"Servicio {tipo}", precio, moneda = "BOB" }));

    private async Task<Guid> ContratarAsesoramientoAsync()
    {
        var pacienteId = Guid.NewGuid();
        await Escenario.ProcesarAsync(factory, "paciente.registrado", Escenario.PacienteRegistradoJson(pacienteId));
        await Escenario.AsegurarServicioAsync(_client, "ASESORAMIENTO", 100m);
        var contrato = await AfirmarOkAsync(await _client.PostAsJsonAsync("/api/contratos",
            new { pacienteId, tipoServicio = "ASESORAMIENTO" }));
        return contrato.GetProperty("contratoId").GetGuid();
    }

    [Fact]
    public async Task CrearServicio_Devuelve200ConElServicioCreado()
    {
        var servicio = await CrearServicioAsync("EVALUACION", 200m);

        Assert.NotEqual(Guid.Empty, servicio.GetProperty("servicioId").GetGuid());
        Assert.Equal("EVALUACION", servicio.GetProperty("tipo").GetString());
        Assert.Equal(200m, servicio.GetProperty("precio").GetDecimal());
        Assert.True(servicio.GetProperty("activo").GetBoolean());
    }

    [Fact]
    public async Task ActualizarPrecioYDesactivar_Devuelven200ConElServicioActualizado()
    {
        await Escenario.AsegurarServicioAsync(_client, "CATERING", 1000m);
        var servicios = await _client.GetFromJsonAsync<List<JsonElement>>("/api/servicios?activos=true", Escenario.Json);
        var servicioId = servicios!.Single(s => s.GetProperty("tipo").GetString() == "CATERING").GetProperty("servicioId").GetGuid();

        var actualizado = await AfirmarOkAsync(await _client.PutAsJsonAsync($"/api/servicios/{servicioId}/precio", new { precio = 1200m, moneda = "BOB" }));
        var desactivado = await AfirmarOkAsync(await _client.DeleteAsync($"/api/servicios/{servicioId}"));

        Assert.Equal(servicioId, actualizado.GetProperty("servicioId").GetGuid());
        Assert.Equal(1200m, actualizado.GetProperty("precio").GetDecimal());
        Assert.Equal(servicioId, desactivado.GetProperty("servicioId").GetGuid());
        Assert.False(desactivado.GetProperty("activo").GetBoolean());
    }

    [Fact]
    public async Task Contratar_Devuelve200ConElContratoComoLoDevuelveSuGet()
    {
        var pacienteId = Guid.NewGuid();
        await Escenario.ProcesarAsync(factory, "paciente.registrado", Escenario.PacienteRegistradoJson(pacienteId));
        await Escenario.AsegurarServicioAsync(_client, "ASESORAMIENTO", 100m);

        var creado = await AfirmarOkAsync(await _client.PostAsJsonAsync("/api/contratos", new { pacienteId, tipoServicio = "ASESORAMIENTO" }));
        var leido = await Escenario.ObtenerContratoAsync(_client, creado.GetProperty("contratoId").GetGuid());

        Assert.Equal(leido.GetRawText(), creado.GetRawText());
        Assert.Equal(pacienteId, creado.GetProperty("pacienteId").GetGuid());
        Assert.Equal("ACTIVO", creado.GetProperty("estado").GetString());
        Assert.NotEqual(JsonValueKind.Null, creado.GetProperty("factura").ValueKind);
    }

    [Fact]
    public async Task RegistrarPago_Devuelve200ConElContratoPagado()
    {
        var contratoId = await ContratarAsesoramientoAsync();

        var contrato = await AfirmarOkAsync(await _client.PostAsJsonAsync($"/api/contratos/{contratoId}/pago", new { monto = 113m, moneda = "BOB" }));

        Assert.Equal(contratoId, contrato.GetProperty("contratoId").GetGuid());
        Assert.Equal(113m, contrato.GetProperty("pago").GetProperty("monto").GetDecimal());
    }

    [Fact]
    public async Task Cancelar_Devuelve200ConElContratoCancelado()
    {
        var contratoId = await ContratarAsesoramientoAsync();

        var contrato = await AfirmarOkAsync(await _client.PostAsync($"/api/contratos/{contratoId}/cancelar", null));

        Assert.Equal(contratoId, contrato.GetProperty("contratoId").GetGuid());
        Assert.Equal("CANCELADO", contrato.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task PagarControl_Devuelve200ConElControlPagado()
    {
        var pacienteId = Guid.NewGuid();
        await Escenario.AsegurarServicioAsync(_client, "EVALUACION", 200m);
        var evaluacion = JsonSerializer.Serialize(new { pacienteId, evaluacionId = Guid.NewGuid(), fecha = "2026-03-10", tipo = "CONTROL" });
        await Escenario.ProcesarAsync(factory, "evaluacion.registrada", evaluacion);
        var controles = await _client.GetFromJsonAsync<List<JsonElement>>($"/api/pacientes/{pacienteId}/controles", Escenario.Json);
        var controlId = Assert.Single(controles!).GetProperty("controlId").GetGuid();

        var control = await AfirmarOkAsync(await _client.PostAsync($"/api/controles/{controlId}/pago", null));

        Assert.Equal(controlId, control.GetProperty("controlId").GetGuid());
        Assert.True(control.GetProperty("pagado").GetBoolean());
    }

    [Fact]
    public async Task Health_EsAnonimoYDevuelveJsonConLaBaseYElBroker()
    {
        var anonimo = factory.CreateClient();
        anonimo.DefaultRequestHeaders.Authorization = null;

        var salud = await AfirmarOkAsync(await anonimo.GetAsync("/health"));

        Assert.Equal("DISPONIBLE", salud.GetProperty("estado").GetString());
        var componentes = salud.GetProperty("componentes").EnumerateArray()
            .ToDictionary(c => c.GetProperty("nombre").GetString()!, c => c.GetProperty("estado").GetString());
        Assert.Equal(new Dictionary<string, string?> { ["baseDeDatos"] = "DISPONIBLE", ["broker"] = "DISPONIBLE" }, componentes);
    }

    [Fact]
    public async Task Health_ConElBrokerCaido_Devuelve503ConElComponenteNoDisponible()
    {
        using var sinBroker = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RabbitMq:Habilitado", "true");
            builder.UseSetting("RabbitMq:UserName", "usuario-de-prueba");
            builder.UseSetting("RabbitMq:Password", "clave-de-prueba");
            builder.UseSetting("RabbitMq:HostName", "127.0.0.1");
            builder.UseSetting("RabbitMq:Port", "1");
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        });

        var respuesta = await sinBroker.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, respuesta.StatusCode);
        var salud = await respuesta.Content.ReadFromJsonAsync<JsonElement>(Escenario.Json);
        Assert.Equal("NO_DISPONIBLE", salud.GetProperty("estado").GetString());
        var broker = salud.GetProperty("componentes").EnumerateArray().Single(c => c.GetProperty("nombre").GetString() == "broker");
        Assert.Equal("NO_DISPONIBLE", broker.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task TokenConVariosRoles_Devuelve403AccesoDenegadoAunqueUnoSeaAdmin()
    {
        var cliente = factory.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenConRoles("paciente", "admin"));

        var respuesta = await cliente.GetAsync("/api/servicios");

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ACCESO_DENEGADO", cuerpo.GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task SinToken_UnPathSinAtributoDeAutorizacion_Devuelve401PorLaPoliticaPorDefecto()
    {
        var anonimo = factory.CreateClient();
        anonimo.DefaultRequestHeaders.Authorization = null;

        var respuesta = await anonimo.GetAsync("/api/no-existe");

        Assert.Equal(HttpStatusCode.Unauthorized, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("NO_AUTENTICADO", cuerpo.GetProperty("codigo").GetString());
    }

    private static string TokenConRoles(params string[] roles)
    {
        var credenciales = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ContratosWebApplicationFactory.SecretoJwt)),
            SecurityAlgorithms.HmacSha256);
        var claims = roles.Select(r => new Claim("rol", r)).Prepend(new Claim(JwtRegisteredClaimNames.Sub, "tests"));
        var token = new JwtSecurityToken("nurtricenter-gateway", "nurtricenter-api", claims,
            expires: DateTime.UtcNow.AddMinutes(30), signingCredentials: credenciales);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
