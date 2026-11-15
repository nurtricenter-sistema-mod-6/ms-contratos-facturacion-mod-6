using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Contratos.Application.Ports;
using Contratos.Infrastructure.Messaging;
using Contratos.Infrastructure.Persistence;
using Contratos.IntegrationTests.Setup;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Contratos.IntegrationTests.Flujos;

// K4 (M4): con el publicador real (OutboxIntegrationEventPublisher), el evento de
// integración se guarda en OutboxMessages en la misma transacción que el agregado.
// El relay no corre (RabbitMq:Habilitado=false), así que la fila queda pendiente.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F10-Outbox")]
public sealed class OutboxTests : IClassFixture<ContratosWebApplicationFactory>
{
    private readonly ContratosWebApplicationFactory _factory;
    private readonly WebApplicationFactory<Program> _conOutbox;
    private readonly HttpClient _client;

    public OutboxTests(ContratosWebApplicationFactory factory)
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

    private async Task<int> ContarOutboxAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ContratosDbContext>().OutboxMessages.CountAsync();
    }

    [Fact]
    public async Task ContratarCatering_GuardaElContratoYUnaFilaPendienteDeServicioContratado()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(_factory, _client, new DateOnly(2026, 3, 12));

        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("PENDIENTE_CONFIRMACION", contrato.GetProperty("estado").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();
        var filas = (await db.OutboxMessages.AsNoTracking().Where(o => o.RoutingKey == "servicio.contratado").ToListAsync())
            .Where(o => JsonDocument.Parse(o.Payload).RootElement.GetProperty("contratoId").GetGuid() == contratoId)
            .ToList();
        var fila = Assert.Single(filas);
        Assert.Equal("ServicioContratadoIntegrationEvent", fila.Tipo);
        Assert.Null(fila.ProcesadoEn);
        var payload = JsonDocument.Parse(fila.Payload).RootElement;
        Assert.Equal(pacienteId, payload.GetProperty("pacienteId").GetGuid());
        Assert.Equal("CATERING", payload.GetProperty("tipoServicio").GetString());
    }

    [Fact]
    public async Task ContratacionRechazadaPorC3_NoEscribeFilaDeOutbox()
    {
        var (pacienteId, _) = await Escenario.ContratarCateringAsync(_factory, _client, new DateOnly(2026, 3, 12));
        var filasAntes = await ContarOutboxAsync();

        var respuesta = await _client.PostAsJsonAsync("/api/contratos", new { pacienteId, tipoServicio = "CATERING" });

        Assert.Equal(HttpStatusCode.Conflict, respuesta.StatusCode);
        Assert.Equal(filasAntes, await ContarOutboxAsync());
    }
}
