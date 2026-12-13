using System.Net.Http.Json;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Application.Ports;
using Contratos.Domain.Shared;
using Contratos.Infrastructure.Correlacion;
using Contratos.Infrastructure.Messaging;
using Contratos.Infrastructure.Outbox;
using Contratos.Infrastructure.Persistence;
using Contratos.Infrastructure.Tareas;
using Contratos.IntegrationTests.Setup;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Contratos.IntegrationTests.Correlacion;

// H3 (3), (4) y (5): cada fila de outbox guarda el correlation_id del contexto; la saga lo
// hereda del mensaje que consume y el job de TIMEOUT abre uno nuevo por ejecución.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F12-Correlacion")]
public sealed class CorrelacionOutboxTests : IClassFixture<ContratosWebApplicationFactory>
{
    private const string Patron = "^[A-Za-z0-9._-]{1,64}$";

    private readonly ContratosWebApplicationFactory _factory;
    private readonly WebApplicationFactory<Program> _conOutbox;
    private readonly HttpClient _client;

    public CorrelacionOutboxTests(ContratosWebApplicationFactory factory)
    {
        _factory = factory;
        _conOutbox = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IIntegrationEventPublisher>();
            services.AddScoped<IIntegrationEventPublisher, OutboxIntegrationEventPublisher>();
        }));
        _client = _conOutbox.CreateClient();
        _client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ContratosWebApplicationFactory.Token("admin"));
    }

    private async Task<List<OutboxMessage>> FilasDeAsync(string routingKey, Guid contratoId)
    {
        using var scope = _factory.Services.CreateScope();
        var texto = contratoId.ToString();
        return await scope.ServiceProvider.GetRequiredService<ContratosDbContext>().OutboxMessages.AsNoTracking()
            .Where(o => o.RoutingKey == routingKey && o.Payload.Contains(texto))
            .ToListAsync();
    }

    private Task<ResultadoProcesamiento> ProcesarAsync(string routingKey, string json, string messageId, string? correlationId) =>
        _conOutbox.Services.GetRequiredService<ProcesadorMensajeIntegracion>()
            .ProcesarAsync(routingKey, messageId, json, redelivered: false, CancellationToken.None, correlationId);

    private static ContratoCanceladoIntegrationEvent EventoDePrueba() =>
        new(Guid.NewGuid(), Guid.NewGuid(), TipoServicio.EVALUACION, Guid.NewGuid(), new DateOnly(2026, 3, 10), null);

    private async Task<OutboxMessage> EscribirYLeerAsync()
    {
        var evento = EventoDePrueba();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();
            await new OutboxIntegrationEventPublisher(db).PublishAsync(evento);
            await db.SaveChangesAsync();
        }
        return Assert.Single(await FilasDeAsync("contrato.cancelado", evento.ContratoId));
    }

    [Fact]
    public async Task EscribirConIdEnContexto_LaFilaGuardaEseId()
    {
        OutboxMessage fila;
        using (ContextoDeCorrelacion.Establecer("ctx-outbox-1"))
            fila = await EscribirYLeerAsync();

        Assert.Equal("ctx-outbox-1", fila.CorrelationId);
    }

    [Fact]
    public async Task EscribirSinContexto_LaFilaGuardaUnIdNuevoValido()
    {
        var fila = await EscribirYLeerAsync();

        Assert.Matches(Patron, fila.CorrelationId ?? "");
    }

    [Fact]
    public async Task ContratarConCabecera_LaFilaDeServicioContratadoLlevaEseId()
    {
        var pacienteId = Guid.NewGuid();
        await Escenario.ProcesarAsync(_factory, "paciente.registrado", Escenario.PacienteRegistradoJson(pacienteId));
        await Escenario.ProcesarAsync(_factory, "plan_nutricional.creado", Escenario.PlanCreadoJson(pacienteId, new DateOnly(2026, 3, 12), 15));
        await Escenario.AsegurarServicioAsync(_client, "CATERING", 1000m);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, "/api/contratos")
        {
            Content = JsonContent.Create(new { pacienteId, tipoServicio = "CATERING" }),
        };
        peticion.Headers.Add(ContextoDeCorrelacion.Cabecera, "http-contratar-1");

        var respuesta = await _client.SendAsync(peticion);

        respuesta.EnsureSuccessStatusCode();
        var contratoId = (await respuesta.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("contratoId").GetGuid();
        var fila = Assert.Single(await FilasDeAsync("servicio.contratado", contratoId));
        Assert.Equal("http-contratar-1", fila.CorrelationId);
    }

    [Fact]
    public async Task CalendarioCreadoConCorrelationId_ContratoConfirmadoYFacturaEmitidaLoHeredan()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(_factory, _client, new DateOnly(2026, 3, 12));

        var resultado = await ProcesarAsync("calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId),
            Guid.NewGuid().ToString(), "saga-catering-x");

        Assert.Equal(ResultadoProcesamiento.Confirmado, resultado);
        Assert.Equal("saga-catering-x", Assert.Single(await FilasDeAsync("contrato.confirmado", contratoId)).CorrelationId);
        Assert.Equal("saga-catering-x", Assert.Single(await FilasDeAsync("factura.emitida", contratoId)).CorrelationId);
    }

    [Fact]
    public async Task MensajeSinCorrelationIdValido_LosEventosHeredanElMessageId()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(_factory, _client, new DateOnly(2026, 3, 12));
        var messageId = Guid.NewGuid().ToString();

        await ProcesarAsync("calendario.rechazado", Escenario.CalendarioRechazadoJson(contratoId, pacienteId),
            messageId, "no valido");

        Assert.Equal(messageId, Assert.Single(await FilasDeAsync("contrato.anulado", contratoId)).CorrelationId);
    }

    [Fact]
    public async Task JobDeTimeout_AbreUnIdNuevoPorEjecucion()
    {
        var (_, contratoId) = await Escenario.ContratarCateringAsync(_factory, _client, new DateOnly(2026, 3, 12));
        var job = _conOutbox.Services.GetServices<IHostedService>().OfType<TareasProgramadasBackgroundService>().Single();
        var original = _factory.Reloj.Ahora;

        try
        {
            _factory.Reloj.Ahora = original.AddMinutes(11);
            using (ContextoDeCorrelacion.Establecer("contexto-ajeno"))
                await job.EjecutarCicloAsync(CancellationToken.None);
        }
        finally
        {
            _factory.Reloj.Ahora = original;
        }

        var fila = Assert.Single(await FilasDeAsync("contrato.anulado", contratoId));
        Assert.NotEqual("contexto-ajeno", fila.CorrelationId);
        Assert.Matches(Patron, fila.CorrelationId ?? "");
    }
}
