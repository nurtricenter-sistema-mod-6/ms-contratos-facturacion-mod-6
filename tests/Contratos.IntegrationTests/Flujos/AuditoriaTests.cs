using System.Net.Http.Json;
using System.Text.Json;
using Contratos.IntegrationTests.Setup;

namespace Contratos.IntegrationTests.Flujos;

// S23: fecha_creacion y fecha_modificacion las fija la persistencia con el reloj
// inyectado (S21) y se devuelven en UTC-4 (-04:00).
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F7-Auditoria")]
public sealed class AuditoriaTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task ServicioCreadoYModificado_DevuelveAmbasFechasEnMenosCuatro()
    {
        var original = factory.Reloj.Ahora;
        var creacion = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(-4));
        var modificacion = new DateTimeOffset(2026, 3, 2, 18, 30, 0, TimeSpan.FromHours(-4));
        Guid servicioId;

        try
        {
            factory.Reloj.Ahora = creacion;
            var creado = await _client.PostAsJsonAsync("/api/servicios",
                new { tipo = "EVALUACION", nombre = "Evaluación de auditoría", precio = 200m, moneda = "BOB" });
            creado.EnsureSuccessStatusCode();
            // S27: la creación devuelve el servicio completo, no un Guid suelto.
            servicioId = (await creado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("servicioId").GetGuid();

            factory.Reloj.Ahora = modificacion;
            var actualizado = await _client.PutAsJsonAsync($"/api/servicios/{servicioId}/precio", new { precio = 250m, moneda = "BOB" });
            actualizado.EnsureSuccessStatusCode();
        }
        finally
        {
            factory.Reloj.Ahora = original;
        }

        var servicios = await _client.GetFromJsonAsync<List<JsonElement>>("/api/servicios", Escenario.Json);
        var servicio = Assert.Single(servicios!, s => s.GetProperty("servicioId").GetGuid() == servicioId);
        Assert.Equal("2026-03-01T09:00:00-04:00", servicio.GetProperty("fechaCreacion").GetString());
        Assert.Equal("2026-03-02T18:30:00-04:00", servicio.GetProperty("fechaModificacion").GetString());
    }

    // RegistrarPago solo asigna el objeto de valor Contrato.Pago (owned): la
    // persistencia debe tratarlo como una modificación del contrato.
    [Fact]
    public async Task PagarElContrato_ActualizaLaFechaDeModificacionDelContrato()
    {
        var original = factory.Reloj.Ahora;
        var pacienteId = Guid.NewGuid();
        Guid contratoId;

        try
        {
            await Escenario.ProcesarAsync(factory, "paciente.registrado", Escenario.PacienteRegistradoJson(pacienteId));
            await Escenario.AsegurarServicioAsync(_client, "ASESORAMIENTO", 100m);
            var contratado = await _client.PostAsJsonAsync("/api/contratos", new { pacienteId, tipoServicio = "ASESORAMIENTO" });
            contratado.EnsureSuccessStatusCode();
            contratoId = (await contratado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("contratoId").GetGuid();

            factory.Reloj.Ahora = original.AddMinutes(7);
            var pagado = await _client.PostAsJsonAsync($"/api/contratos/{contratoId}/pago", new { monto = 113m, moneda = "BOB" });
            pagado.EnsureSuccessStatusCode();
        }
        finally
        {
            factory.Reloj.Ahora = original;
        }

        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("2026-03-10T12:00:00-04:00", contrato.GetProperty("fechaCreacion").GetString());
        Assert.Equal("2026-03-10T12:07:00-04:00", contrato.GetProperty("fechaModificacion").GetString());
    }

    [Fact]
    public async Task ConfirmarElContrato_ActualizaSoloLaFechaDeModificacion()
    {
        var original = factory.Reloj.Ahora;
        Guid contratoId;

        try
        {
            var (pacienteId, id) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));
            contratoId = id;
            factory.Reloj.Ahora = original.AddMinutes(5);
            await Escenario.ProcesarAsync(factory, "calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId));
        }
        finally
        {
            factory.Reloj.Ahora = original;
        }

        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("2026-03-10T12:00:00-04:00", contrato.GetProperty("fechaCreacion").GetString());
        Assert.Equal("2026-03-10T12:05:00-04:00", contrato.GetProperty("fechaModificacion").GetString());
    }
}
