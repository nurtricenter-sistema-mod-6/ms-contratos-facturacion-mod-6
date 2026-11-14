using System.Text.Json;
using Contratos.Application.Integracion.Manejadores;
using Contratos.Application.Saga.AnularContratoCatering;
using Contratos.Application.Saga.ConfirmarContratoCatering;
using Contratos.Domain.Shared;
using MediatR;

namespace Contratos.Application.Tests.Saga;

// S22: respuestas de ms-catering (Python, snake_case). Un payload sin contrato_id
// incumple el contrato y debe ir a la DLQ (JsonException, M3).
[Trait("Capa", "Unit")]
public class ManejadoresCalendarioTests
{
    private sealed class SenderEspia : ISender
    {
        public List<object> Enviados { get; } = [];

        public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            Enviados.Add(request);
            return Task.FromResult(default(TResponse)!);
        }

        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : IRequest
        {
            Enviados.Add(request!);
            return Task.CompletedTask;
        }

        public Task<object?> Send(object request, CancellationToken cancellationToken = default)
        {
            Enviados.Add(request);
            return Task.FromResult<object?>(null);
        }

        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task CalendarioCreado_ConContratoId_EnviaConfirmarContrato()
    {
        var sender = new SenderEspia();
        var contratoId = Guid.NewGuid();
        var json = $$"""{"calendario_id":"{{Guid.NewGuid()}}","contrato_id":"{{contratoId}}","paciente_id":"{{Guid.NewGuid()}}","fecha_inicio":"2026-03-12","fecha_fin":"2026-03-26","total_dias":15}""";

        await new CalendarioCreadoManejador(sender).ManejarAsync(json, CancellationToken.None);

        var comando = Assert.IsType<ConfirmarContratoCateringCommand>(Assert.Single(sender.Enviados));
        Assert.Equal(contratoId, comando.ContratoId);
    }

    // INC-4 (opción A): un calendario creado por un admin trae contrato_id null; es un caso
    // válido del catálogo (§5, L25) y no pertenece a la saga: se ignora, sin DLQ.
    [Theory]
    [InlineData("""{"calendario_id":"c0000000-0000-0000-0000-000000000001","contrato_id":null,"paciente_id":"a0000000-0000-0000-0000-000000000001"}""")]
    [InlineData("""{"calendario_id":"c0000000-0000-0000-0000-000000000001","paciente_id":"a0000000-0000-0000-0000-000000000001"}""")]
    public async Task CalendarioCreado_SinContratoId_EsUnCalendarioFueraDeLaSagaYSeIgnora(string json)
    {
        var sender = new SenderEspia();

        await new CalendarioCreadoManejador(sender)
            .ManejarAsync(json, CancellationToken.None);

        Assert.Empty(sender.Enviados);
    }

    [Fact]
    public async Task CalendarioCreado_ConContratoIdVacio_IncumpleElContrato()
    {
        var sender = new SenderEspia();
        var json = $$"""{"calendario_id":"{{Guid.NewGuid()}}","contrato_id":"{{Guid.Empty}}","paciente_id":"{{Guid.NewGuid()}}"}""";

        await Assert.ThrowsAsync<JsonException>(() =>
            new CalendarioCreadoManejador(sender).ManejarAsync(json, CancellationToken.None));
        Assert.Empty(sender.Enviados);
    }

    [Fact]
    public async Task CalendarioRechazado_EnviaAnularConMotivoDeCalendario()
    {
        var sender = new SenderEspia();
        var contratoId = Guid.NewGuid();
        var json = $$"""{"contrato_id":"{{contratoId}}","paciente_id":"{{Guid.NewGuid()}}","motivo_codigo":"CALENDARIO_SOLAPADO","motivo":"Ya existe un calendario en esas fechas"}""";

        await new CalendarioRechazadoManejador(sender).ManejarAsync(json, CancellationToken.None);

        var comando = Assert.IsType<AnularContratoCateringCommand>(Assert.Single(sender.Enviados));
        Assert.Equal(contratoId, comando.ContratoId);
        Assert.Equal(MotivoAnulacion.CALENDARIO_RECHAZADO, comando.Motivo);
        Assert.Equal("CALENDARIO_SOLAPADO: Ya existe un calendario en esas fechas", comando.Descripcion);
    }

    [Fact]
    public async Task CalendarioRechazado_ConContratoIdVacio_IncumpleElContrato()
    {
        var sender = new SenderEspia();
        var json = $$"""{"contrato_id":"{{Guid.Empty}}","paciente_id":"{{Guid.NewGuid()}}","motivo_codigo":"X","motivo":"y"}""";

        await Assert.ThrowsAsync<JsonException>(() =>
            new CalendarioRechazadoManejador(sender).ManejarAsync(json, CancellationToken.None));
        Assert.Empty(sender.Enviados);
    }
}
