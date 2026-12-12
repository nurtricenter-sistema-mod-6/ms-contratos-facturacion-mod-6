using Contratos.Application.Errors;
using Contratos.Application.Integracion.Manejadores;
using Contratos.Application.Ports;
using Contratos.Domain.Shared;
using Contratos.Infrastructure.Messaging;
using Contratos.Infrastructure.Persistence;
using Contratos.IntegrationTests.Setup;
using Joseco.DDD.Core.Results;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Contratos.IntegrationTests.Flujos;

// M5: el inbox (message_id) y el efecto del manejador se guardan en una sola transacción.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F4-InboxAtomico")]
public sealed class InboxAtomicoTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    // Ejecuta el manejador real de paciente.registrado (que escribe y guarda la
    // réplica) y después falla, como si el proceso cayera antes de marcar el inbox.
    private sealed class ManejadorQueEscribeYFalla(PacienteRegistradoManejador real) : IManejadorEventoIntegracion
    {
        public string RoutingKey => "paciente.registrado";

        public async Task ManejarAsync(string payloadJson, CancellationToken ct)
        {
            await real.ManejarAsync(payloadJson, ct);
            throw new InvalidOperationException("Caída simulada después del efecto.");
        }
    }

    private sealed class ManejadorQueLanza(Func<Exception> fallo) : IManejadorEventoIntegracion
    {
        public string RoutingKey => "paciente.registrado";

        public Task ManejarAsync(string payloadJson, CancellationToken ct) => throw fallo();
    }

    private Task<ResultadoProcesamiento> ProcesarConFalloAsync(Func<Exception> fallo, bool redelivered)
    {
        var conFallo = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IManejadorEventoIntegracion>();
            services.AddScoped<IManejadorEventoIntegracion>(_ => new ManejadorQueLanza(fallo));
        }));
        return conFallo.Services.GetRequiredService<ProcesadorMensajeIntegracion>()
            .ProcesarAsync("paciente.registrado", Guid.NewGuid().ToString(),
                Escenario.PacienteRegistradoJson(Guid.NewGuid()), redelivered, CancellationToken.None);
    }

    // M3: a rejected business rule is deterministic; retrying it would fail the same way.
    [Fact]
    public async Task DomainExceptionEnLaPrimeraEntrega_VaDirectoALaDlq()
    {
        var resultado = await ProcesarConFalloAsync(
            () => new DomainException(CatalogoErrors.CatalogoMalConfigurado()), redelivered: false);

        Assert.Equal(ResultadoProcesamiento.AlDeadLetter, resultado);
    }

    // M3: a concurrency race is transient (saga vs. TIMEOUT job): retried once.
    [Fact]
    public async Task ConflictoDeConcurrenciaEnLaPrimeraEntrega_SeReintenta()
    {
        var resultado = await ProcesarConFalloAsync(
            () => new DbUpdateConcurrencyException("Carrera simulada."), redelivered: false);

        Assert.Equal(ResultadoProcesamiento.Reintentar, resultado);
    }

    [Fact]
    public async Task ManejadorQueFallaDespuesDeEscribir_NoDejaNiEfectoNiMarcaDeInbox()
    {
        var conFallo = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddScoped<PacienteRegistradoManejador>();
            services.RemoveAll<IManejadorEventoIntegracion>();
            services.AddScoped<IManejadorEventoIntegracion, ManejadorQueEscribeYFalla>();
        }));
        var pacienteId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();

        var resultado = await conFallo.Services.GetRequiredService<ProcesadorMensajeIntegracion>()
            .ProcesarAsync("paciente.registrado", messageId, Escenario.PacienteRegistradoJson(pacienteId), false, CancellationToken.None);

        Assert.Equal(ResultadoProcesamiento.Reintentar, resultado);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();
        Assert.False(await db.PacientesConocidos.AnyAsync(p => p.PacienteId == PacienteId.From(pacienteId)));
        Assert.False(await db.EventosProcesados.AnyAsync(e => e.MessageId == messageId));
    }

    [Fact]
    public async Task MismoMensajeDosVeces_LaSegundaEsDuplicadoYHayUnaSolaFila()
    {
        var pacienteId = Guid.NewGuid();
        var messageId = Guid.NewGuid().ToString();
        var json = Escenario.PacienteRegistradoJson(pacienteId);

        var primera = await Escenario.ProcesarAsync(factory, "paciente.registrado", json, messageId);
        var segunda = await Escenario.ProcesarAsync(factory, "paciente.registrado", json, messageId);

        Assert.Equal(ResultadoProcesamiento.Confirmado, primera);
        Assert.Equal(ResultadoProcesamiento.Duplicado, segunda);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();
        Assert.Equal(1, await db.EventosProcesados.CountAsync(e => e.MessageId == messageId));
        Assert.Equal(1, await db.PacientesConocidos.CountAsync(p => p.PacienteId == PacienteId.From(pacienteId)));
    }

    [Fact]
    public async Task PayloadQueIncumpleElContrato_VaALaDlqSinMarcaDeInbox()
    {
        var messageId = Guid.NewGuid().ToString();

        var resultado = await Escenario.ProcesarAsync(factory, "calendario.creado", "{\"calendario_id\":\"x\"", messageId);

        Assert.Equal(ResultadoProcesamiento.AlDeadLetter, resultado);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();
        Assert.False(await db.EventosProcesados.AnyAsync(e => e.MessageId == messageId));
    }
}
