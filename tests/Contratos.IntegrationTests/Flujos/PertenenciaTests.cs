using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Contratos.IntegrationTests.Setup;

namespace Contratos.IntegrationTests.Flujos;

// S4 (REGLAS-MINIMAS): con rol paciente, las facturas y los controles solo se leen si el claim
// paciente_id del token es el paciente de la ruta; sin claim o con otro paciente, 403.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F8-Pertenencia")]
public sealed class PertenenciaTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private static readonly Guid PacienteA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid PacienteB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private HttpClient Cliente(string rol, Guid? pacienteId = null)
    {
        var cliente = factory.CreateClient();
        cliente.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ContratosWebApplicationFactory.Token(rol, pacienteId));
        return cliente;
    }

    private static async Task AfirmarErrorAsync(HttpResponseMessage respuesta, HttpStatusCode esperado, string codigo)
    {
        Assert.Equal(esperado, respuesta.StatusCode);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(codigo, cuerpo.GetProperty("codigo").GetString());
        Assert.False(string.IsNullOrWhiteSpace(cuerpo.GetProperty("mensaje").GetString()));
    }

    [Theory]
    [InlineData("facturas")]
    [InlineData("controles")]
    public async Task PacienteConsultaLoSuyo_Devuelve200(string recurso)
    {
        var respuesta = await Cliente("paciente", PacienteA).GetAsync($"/api/pacientes/{PacienteA}/{recurso}");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }

    [Theory]
    [InlineData("facturas")]
    [InlineData("controles")]
    public async Task PacienteConsultaDeOtroPaciente_Devuelve403AccesoDenegado(string recurso)
    {
        var respuesta = await Cliente("paciente", PacienteA).GetAsync($"/api/pacientes/{PacienteB}/{recurso}");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Forbidden, "ACCESO_DENEGADO");
    }

    [Theory]
    [InlineData("facturas")]
    [InlineData("controles")]
    public async Task PacienteSinClaimPacienteId_Devuelve403AccesoDenegado(string recurso)
    {
        var respuesta = await Cliente("paciente").GetAsync($"/api/pacientes/{PacienteA}/{recurso}");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Forbidden, "ACCESO_DENEGADO");
    }

    [Theory]
    [InlineData("facturas")]
    [InlineData("controles")]
    public async Task AdminConsultaCualquierPaciente_Devuelve200(string recurso)
    {
        var respuesta = await Cliente("admin").GetAsync($"/api/pacientes/{PacienteB}/{recurso}");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }

    [Fact]
    public async Task RolSinPermiso_Devuelve403AccesoDenegado()
    {
        var respuesta = await Cliente("cocina", PacienteA).GetAsync($"/api/pacientes/{PacienteA}/facturas");

        await AfirmarErrorAsync(respuesta, HttpStatusCode.Forbidden, "ACCESO_DENEGADO");
    }
}
