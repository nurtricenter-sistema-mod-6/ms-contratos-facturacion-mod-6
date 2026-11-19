using System.Text.Json;
using Contratos.Application.Integracion.Manejadores;
using MediatR;

namespace Contratos.Application.Tests.Integracion;

// INC-17 (M3, DESIGN.md §9.2): un evento entrante sin un id obligatorio, o con el id
// vacío, incumple el contrato y lanza JsonException, para que el consumidor lo mande
// directo a la DLQ en vez de reintentarlo.
[Trait("Capa", "Unit")]
public class ManejadoresIdObligatorioTests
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

    private static readonly string Vacio = Guid.Empty.ToString();
    private static readonly string Valido = "a0000000-0000-0000-0000-000000000001";

    [Theory]
    [InlineData("""{"nombre":"Ana Pérez","nroIdentificacion":"123","contacto":{"telefono":"1","email":"a@b.c","direccion":"x"}}""")]
    [InlineData("""{"pacienteId":"00000000-0000-0000-0000-000000000000","nombre":"Ana Pérez","nroIdentificacion":"123","contacto":{"telefono":"1","email":"a@b.c","direccion":"x"}}""")]
    public async Task PacienteRegistrado_SinPacienteId_IncumpleElContrato(string json)
    {
        // Arrange
        var sender = new SenderEspia();

        // Act / Assert
        await Assert.ThrowsAsync<JsonException>(() =>
            new PacienteRegistradoManejador(sender).ManejarAsync(json, CancellationToken.None));
        Assert.Empty(sender.Enviados);
    }

    [Theory]
    [InlineData("paciente_id")]
    [InlineData("plan_id")]
    public async Task PlanNutricionalCreado_ConIdVacio_IncumpleElContrato(string campoVacio)
    {
        // Arrange
        var sender = new SenderEspia();
        var pacienteId = campoVacio == "paciente_id" ? Vacio : Valido;
        var planId = campoVacio == "plan_id" ? Vacio : Valido;
        var json = $$"""{"plan_id":"{{planId}}","paciente_id":"{{pacienteId}}","fecha_inicio":"2026-03-12","duracion_dias":15}""";

        // Act / Assert
        await Assert.ThrowsAsync<JsonException>(() =>
            new PlanNutricionalCreadoManejador(sender).ManejarAsync(json, CancellationToken.None));
        Assert.Empty(sender.Enviados);
    }

    [Theory]
    [InlineData("pacienteId")]
    [InlineData("evaluacionId")]
    public async Task EvaluacionRegistrada_ConIdVacio_IncumpleElContrato(string campoVacio)
    {
        // Arrange
        var sender = new SenderEspia();
        var pacienteId = campoVacio == "pacienteId" ? Vacio : Valido;
        var evaluacionId = campoVacio == "evaluacionId" ? Vacio : Valido;
        var json = $$"""{"pacienteId":"{{pacienteId}}","evaluacionId":"{{evaluacionId}}","fecha":"2026-03-12","tipo":"CONTROL"}""";

        // Act / Assert
        await Assert.ThrowsAsync<JsonException>(() =>
            new EvaluacionRegistradaManejador(sender).ManejarAsync(json, CancellationToken.None));
        Assert.Empty(sender.Enviados);
    }

    // El comportamiento previo se mantiene: un payload válido llega a su comando.
    [Fact]
    public async Task EvaluacionRegistrada_ConIdsValidos_EnviaElComando()
    {
        // Arrange
        var sender = new SenderEspia();
        var json = $$"""{"pacienteId":"{{Valido}}","evaluacionId":"{{Guid.NewGuid()}}","fecha":"2026-03-12","tipo":"CONTROL"}""";

        // Act
        await new EvaluacionRegistradaManejador(sender).ManejarAsync(json, CancellationToken.None);

        // Assert
        Assert.Single(sender.Enviados);
    }
}
