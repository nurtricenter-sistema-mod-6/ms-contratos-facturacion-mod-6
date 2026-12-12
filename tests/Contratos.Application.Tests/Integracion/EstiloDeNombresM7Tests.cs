using Contratos.Application.Integracion.Manejadores;
using Contratos.Application.Integracion.ProcesarPacienteRegistrado;
using Contratos.Application.Integracion.ProcesarPlanAsignado;
using Contratos.Application.Saga.AnularContratoCatering;
using Contratos.Application.Saga.ConfirmarContratoCatering;
using MediatR;

namespace Contratos.Application.Tests.Integracion;

// M7 (REGLAS-MINIMAS.md): cada evento conserva el estilo de nombres de su productor y los
// consumidores toleran los dos. Estos tests mandan a cada manejador el payload en el estilo
// contrario al de su productor; los de EventosJson/ y Saga/ cubren el estilo original.
[Trait("Capa", "Unit")]
public class EstiloDeNombresM7Tests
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

    private static readonly Guid ContratoId = Guid.Parse("c1000000-0000-4000-8000-000000000001");
    private static readonly Guid PacienteId = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private static readonly Guid PlanId = Guid.Parse("b1000000-0000-4000-8000-000000000001");

    [Fact]
    public async Task CalendarioCreado_EnCamelCase_ConfirmaElContrato()
    {
        // Arrange
        var sender = new SenderEspia();
        var json = $$"""{"calendarioId":"{{Guid.NewGuid()}}","contratoId":"{{ContratoId}}","pacienteId":"{{PacienteId}}","fechaInicio":"2026-03-12","fechaFin":"2026-03-26","totalDias":15}""";

        // Act
        await new CalendarioCreadoManejador(sender).ManejarAsync(json, CancellationToken.None);

        // Assert
        var comando = Assert.IsType<ConfirmarContratoCateringCommand>(Assert.Single(sender.Enviados));
        Assert.Equal(ContratoId, comando.ContratoId);
    }

    [Fact]
    public async Task CalendarioRechazado_EnCamelCase_AnulaElContratoConSuMotivo()
    {
        // Arrange
        var sender = new SenderEspia();
        var json = $$"""{"contratoId":"{{ContratoId}}","pacienteId":"{{PacienteId}}","motivoCodigo":"CALENDARIO_SOLAPADO","motivo":"Ya existe un calendario"}""";

        // Act
        await new CalendarioRechazadoManejador(sender).ManejarAsync(json, CancellationToken.None);

        // Assert
        var comando = Assert.IsType<AnularContratoCateringCommand>(Assert.Single(sender.Enviados));
        Assert.Equal(ContratoId, comando.ContratoId);
        Assert.Equal("CALENDARIO_SOLAPADO: Ya existe un calendario", comando.Descripcion);
    }

    [Fact]
    public async Task PlanNutricionalCreado_EnCamelCase_ProcesaElPlan()
    {
        // Arrange
        var sender = new SenderEspia();
        var json = $$"""{"planId":"{{PlanId}}","pacienteId":"{{PacienteId}}","fechaInicio":"2026-09-07","fechaFin":"2026-09-21","duracionDias":15,"estado":"ACTIVO","plantillaOrigenId":null,"necesidad":{"calorias":"2000.00"} }""";

        // Act
        await new PlanNutricionalCreadoManejador(sender).ManejarAsync(json, CancellationToken.None);

        // Assert
        var comando = Assert.IsType<ProcesarPlanAsignadoCommand>(Assert.Single(sender.Enviados));
        Assert.Equal(new ProcesarPlanAsignadoCommand(PacienteId, PlanId, new DateOnly(2026, 9, 7), 15), comando);
    }

    [Fact]
    public async Task PacienteRegistrado_EnSnakeCase_RegistraAlPaciente()
    {
        // Arrange
        var sender = new SenderEspia();
        var json = $$"""{"paciente_id":"{{PacienteId}}","nombre":"Ana Pérez","nro_identificacion":"123","contacto":{"telefono":"1","email":"a@b.c","direccion":"x" },"fecha_registro":"2026-03-01T10:00:00"}""";

        // Act
        await new PacienteRegistradoManejador(sender).ManejarAsync(json, CancellationToken.None);

        // Assert
        var comando = Assert.IsType<ProcesarPacienteRegistradoCommand>(Assert.Single(sender.Enviados));
        Assert.Equal(new ProcesarPacienteRegistradoCommand(PacienteId, "Ana Pérez", "123"), comando);
    }
}
