using System.Text.Json;
using Contratos.Application.IntegrationEvents.Salientes;
using Contratos.Domain.Shared;
using Contratos.Infrastructure.Messaging;
using Contratos.Infrastructure.Persistence;
using Contratos.Infrastructure.Tareas;
using Contratos.IntegrationTests.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Contratos.IntegrationTests.Flujos;

// S22: saga de contratación de catering orquestada por BC3, contra PostgreSQL real.
// S16: cierre diario de los contratos vencidos por el proceso programado.
[Trait("Capa", "Integracion")]
[Trait("Flujo", "F5-SagaCatering")]
public sealed class SagaCateringTests(ContratosWebApplicationFactory factory) : IClassFixture<ContratosWebApplicationFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private TareasProgramadasBackgroundService Job() =>
        factory.Services.GetServices<IHostedService>().OfType<TareasProgramadasBackgroundService>().Single();

    [Fact]
    public async Task ContratarCatering_NacePendienteSinFactura()
    {
        var (_, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));

        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);

        Assert.Equal("PENDIENTE_CONFIRMACION", contrato.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, contrato.GetProperty("factura").ValueKind);
        Assert.Contains(factory.Publisher.Eventos<ServicioContratadoIntegrationEvent>(), e => e.ContratoId == contratoId);
    }

    [Fact]
    public async Task CalendarioCreado_ActivaElContratoEmiteLaFacturaYPublicaContratoConfirmado()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));

        var resultado = await Escenario.ProcesarAsync(factory, "calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId));

        Assert.Equal(ResultadoProcesamiento.Confirmado, resultado);
        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("ACTIVO", contrato.GetProperty("estado").GetString());
        var factura = contrato.GetProperty("factura");
        Assert.Equal("EMITIDA", factura.GetProperty("estado").GetString());
        Assert.Equal(1130m, factura.GetProperty("total").GetDecimal());
        var facturaId = factura.GetProperty("facturaId").GetGuid();
        Assert.Contains(factory.Publisher.Eventos<FacturaEmitidaIntegrationEvent>(), e => e.FacturaId == facturaId && e.ReferenciaId == contratoId);
        var confirmado = Assert.Single(factory.Publisher.Eventos<ContratoConfirmadoIntegrationEvent>(), e => e.ContratoId == contratoId);
        Assert.Equal(facturaId, confirmado.FacturaId);
    }

    // INC-4 (opción A): un calendario creado por un admin (contrato_id null) no es de la saga.
    // Se confirma con el inbox marcado y sin efecto; no va a la DLQ.
    [Fact]
    public async Task CalendarioCreadoSinContrato_SeConfirmaSinEfectoYQuedaEnElInbox()
    {
        var messageId = Guid.NewGuid().ToString();
        var json = JsonSerializer.Serialize(new
        {
            calendario_id = Guid.NewGuid(), contrato_id = (Guid?)null, paciente_id = Guid.NewGuid(),
            fecha_inicio = "2099-01-01", fecha_fin = "2099-01-15", total_dias = 15,
        });
        var publicadosAntes = factory.Publisher.Eventos<ContratoConfirmadoIntegrationEvent>().Count;

        var resultado = await Escenario.ProcesarAsync(factory, "calendario.creado", json, messageId);

        Assert.Equal(ResultadoProcesamiento.Confirmado, resultado);
        Assert.Equal(publicadosAntes, factory.Publisher.Eventos<ContratoConfirmadoIntegrationEvent>().Count);
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ContratosDbContext>();
        Assert.True(await context.EventosProcesados.AnyAsync(e => e.MessageId == messageId));
    }

    [Fact]
    public async Task CalendarioCreadoRepetido_NoEmiteUnaSegundaFactura()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));
        await Escenario.ProcesarAsync(factory, "calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId));

        // Otro message_id con el mismo contenido: el inbox no lo frena, la idempotencia del manejador sí (M6).
        await Escenario.ProcesarAsync(factory, "calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId));

        Assert.Single(factory.Publisher.Eventos<FacturaEmitidaIntegrationEvent>(), e => e.ReferenciaId == contratoId);
    }

    [Fact]
    public async Task CalendarioRechazado_AnulaElContratoSinFacturaYPublicaContratoAnulado()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));

        await Escenario.ProcesarAsync(factory, "calendario.rechazado", Escenario.CalendarioRechazadoJson(contratoId, pacienteId));

        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("ANULADO", contrato.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, contrato.GetProperty("factura").ValueKind);
        var anulado = Assert.Single(factory.Publisher.Eventos<ContratoAnuladoIntegrationEvent>(), e => e.ContratoId == contratoId);
        Assert.Equal(MotivoAnulacion.CALENDARIO_RECHAZADO, anulado.MotivoCodigo);
        Assert.DoesNotContain(factory.Publisher.Eventos<FacturaEmitidaIntegrationEvent>(), e => e.ReferenciaId == contratoId);
    }

    [Fact]
    public async Task SinRespuestaDentroDelPlazo_ElJobLoAnulaPorTimeoutYUnCalendarioTardioNoLoRevive()
    {
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 3, 12));
        var original = factory.Reloj.Ahora;

        try
        {
            factory.Reloj.Ahora = original.AddMinutes(11);
            await Job().EjecutarCicloAsync(CancellationToken.None);
            await Escenario.ProcesarAsync(factory, "calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId));
        }
        finally
        {
            factory.Reloj.Ahora = original;
        }

        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("ANULADO", contrato.GetProperty("estado").GetString());
        var anulado = Assert.Single(factory.Publisher.Eventos<ContratoAnuladoIntegrationEvent>(), e => e.ContratoId == contratoId);
        Assert.Equal(MotivoAnulacion.TIMEOUT, anulado.MotivoCodigo);
        Assert.DoesNotContain(factory.Publisher.Eventos<FacturaEmitidaIntegrationEvent>(), e => e.ReferenciaId == contratoId);
    }

    [Fact]
    public async Task ElJobDiario_CompletaElContratoVencidoYPublicaContratoCompletado()
    {
        // Plan del 2026-02-10 al 2026-02-24: vencido el 2026-03-10 (hoy en La Paz).
        var (pacienteId, contratoId) = await Escenario.ContratarCateringAsync(factory, _client, new DateOnly(2026, 2, 10));
        await Escenario.ProcesarAsync(factory, "calendario.creado", Escenario.CalendarioCreadoJson(contratoId, pacienteId));
        var original = factory.Reloj.Ahora;

        try
        {
            // Un día nuevo obliga al job a correr el cierre aunque otro test ya lo haya corrido hoy.
            factory.Reloj.Ahora = original.AddDays(1);
            await Job().EjecutarCicloAsync(CancellationToken.None);
        }
        finally
        {
            factory.Reloj.Ahora = original;
        }

        Assert.Single(factory.Publisher.Eventos<ContratoCompletadoIntegrationEvent>(), e => e.ContratoId == contratoId);
        var contrato = await Escenario.ObtenerContratoAsync(_client, contratoId);
        Assert.Equal("COMPLETADO", contrato.GetProperty("estado").GetString());
    }
}
