using System.Net.Http.Json;
using System.Text.Json;
using Contratos.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace Contratos.IntegrationTests.Setup;

// Precondiciones comunes: réplica del paciente (eventos de BC1 y BC2 por el
// mismo procesador que usa el consumidor de RabbitMQ) y catálogo por HTTP.
public static class Escenario
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<ResultadoProcesamiento> ProcesarAsync(
        ContratosWebApplicationFactory factory, string routingKey, string json, string? messageId = null) =>
        factory.Services.GetRequiredService<ProcesadorMensajeIntegracion>()
            .ProcesarAsync(routingKey, messageId ?? Guid.NewGuid().ToString(), json, redelivered: false, CancellationToken.None);

    public static string PacienteRegistradoJson(Guid pacienteId) => JsonSerializer.Serialize(new
    {
        pacienteId,
        nombre = "Paciente de integración",
        nroIdentificacion = "7654321",
        contacto = new { telefono = "70000000", email = "p@nur.bo", direccion = "Av. Busch" },
        fechaRegistro = "2026-03-01",
    });

    public static string PlanCreadoJson(Guid pacienteId, DateOnly inicio, int dias) => JsonSerializer.Serialize(new
    {
        plan_id = Guid.NewGuid(),
        paciente_id = pacienteId,
        fecha_inicio = inicio.ToString("yyyy-MM-dd"),
        fecha_fin = inicio.AddDays(dias - 1).ToString("yyyy-MM-dd"),
        duracion_dias = dias,
        estado = "ACTIVO",
    });

    public static string CalendarioCreadoJson(Guid contratoId, Guid pacienteId) => JsonSerializer.Serialize(new
    {
        calendario_id = Guid.NewGuid(),
        contrato_id = contratoId,
        paciente_id = pacienteId,
        fecha_inicio = "2026-03-12",
        fecha_fin = "2026-03-26",
        total_dias = 15,
    });

    public static string CalendarioRechazadoJson(Guid contratoId, Guid pacienteId) => JsonSerializer.Serialize(new
    {
        contrato_id = contratoId,
        paciente_id = pacienteId,
        motivo_codigo = "CALENDARIO_SOLAPADO",
        motivo = "Ya existe un calendario en esas fechas",
    });

    // El catálogo es global a la base del factory: cada tipo se crea una sola vez.
    public static async Task AsegurarServicioAsync(HttpClient client, string tipo, decimal precio)
    {
        var existentes = await client.GetFromJsonAsync<List<JsonElement>>("/api/servicios", Json);
        if (existentes!.Any(s => s.GetProperty("tipo").GetString() == tipo && s.GetProperty("activo").GetBoolean()))
            return;

        var respuesta = await client.PostAsJsonAsync("/api/servicios", new { tipo, nombre = $"Servicio {tipo}", precio, moneda = "BOB" });
        respuesta.EnsureSuccessStatusCode();
    }

    // Paciente con plan activo y un contrato de catering recién contratado (PENDIENTE_CONFIRMACION).
    public static async Task<(Guid PacienteId, Guid ContratoId)> ContratarCateringAsync(
        ContratosWebApplicationFactory factory, HttpClient client, DateOnly inicioPlan, int dias = 15)
    {
        var pacienteId = Guid.NewGuid();
        Assert.Equal(ResultadoProcesamiento.Confirmado, await ProcesarAsync(factory, "paciente.registrado", PacienteRegistradoJson(pacienteId)));
        Assert.Equal(ResultadoProcesamiento.Confirmado, await ProcesarAsync(factory, "plan_nutricional.creado", PlanCreadoJson(pacienteId, inicioPlan, dias)));
        await AsegurarServicioAsync(client, "CATERING", 1000m);

        var respuesta = await client.PostAsJsonAsync("/api/contratos", new { pacienteId, tipoServicio = "CATERING" });
        respuesta.EnsureSuccessStatusCode();
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<JsonElement>(Json);
        return (pacienteId, cuerpo.GetProperty("contratoId").GetGuid());
    }

    public static async Task<JsonElement> ObtenerContratoAsync(HttpClient client, Guid contratoId)
    {
        var respuesta = await client.GetAsync($"/api/contratos/{contratoId}");
        respuesta.EnsureSuccessStatusCode();
        return await respuesta.Content.ReadFromJsonAsync<JsonElement>(Json);
    }
}
