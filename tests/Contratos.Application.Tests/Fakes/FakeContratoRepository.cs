using Contratos.Application.Ports;
using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Fakes;

public sealed class FakeContratoRepository : IContratoRepository
{
    private readonly Dictionary<Guid, Contrato> _contratos = [];

    public IReadOnlyCollection<Contrato> Contratos => _contratos.Values.ToList();

    // Instrumentación de espía para Handle_MismaEvaluacionDosVeces_LaSegundaVezNiSiquieraConsultaLaVigenciaDelCatering.
    public int TieneCateringVigenteEnAsyncLlamadas { get; private set; }

    // S23: en la base la fecha de creación la fija la persistencia; el fake la recibe.
    private readonly Dictionary<Guid, DateTimeOffset> _creadoEn = [];

    public void Agregar(Contrato contrato, DateTimeOffset? creadoEn = null)
    {
        _contratos[contrato.Id] = contrato;
        _creadoEn[contrato.Id] = creadoEn ?? DateTimeOffset.MinValue;
    }

    public Task<Contrato?> GetByIdAsync(Guid id, bool readOnly = false) =>
        Task.FromResult(_contratos.GetValueOrDefault(id));

    public Task AddAsync(Contrato entity)
    {
        _contratos[entity.Id] = entity;
        return Task.CompletedTask;
    }

    public Task<bool> ExisteContratoActivoParaPacienteYTipoAsync(PacienteId pacienteId, TipoServicio tipo) =>
        Task.FromResult(_contratos.Values.Any(c =>
            c.PacienteId == pacienteId && c.Servicio.Tipo == tipo && c.Estado == EstadoContrato.ACTIVO));

    public Task<bool> ExisteCateringActivoParaPacienteAsync(PacienteId pacienteId, DateOnly fecha) =>
        Task.FromResult(_contratos.Values.Any(c =>
            c.PacienteId == pacienteId
            && c.EsCatering()
            && c.Estado is EstadoContrato.ACTIVO or EstadoContrato.PENDIENTE_CONFIRMACION
            && c.Vigencia.EstaVigenteEn(fecha)));

    public Task<bool> TieneCateringVigenteEnAsync(PacienteId pacienteId, DateOnly fecha)
    {
        TieneCateringVigenteEnAsyncLlamadas++;

        return Task.FromResult(_contratos.Values.Any(c =>
            c.PacienteId == pacienteId
            && c.EsCatering()
            && c.Estado == EstadoContrato.ACTIVO
            && c.Vigencia.EstaVigenteEn(fecha)));
    }

    public Task<IReadOnlyCollection<Contrato>> GetActivosVencidosDePacienteYTipoAsync(
        PacienteId pacienteId, TipoServicio tipo, DateOnly hoy) =>
        Task.FromResult<IReadOnlyCollection<Contrato>>(_contratos.Values
            .Where(c => c.PacienteId == pacienteId
                && c.Servicio.Tipo == tipo
                && c.Estado == EstadoContrato.ACTIVO
                && hoy > c.Vigencia.FechaFin)
            .ToList());

    public Task<IReadOnlyCollection<Contrato>> GetActivosVencidosAsync(DateOnly hoy) =>
        Task.FromResult<IReadOnlyCollection<Contrato>>(_contratos.Values
            .Where(c => c.Estado == EstadoContrato.ACTIVO && hoy > c.Vigencia.FechaFin)
            .ToList());

    public Task<IReadOnlyCollection<Contrato>> GetPendientesCreadosAntesDeAsync(DateTimeOffset limite) =>
        Task.FromResult<IReadOnlyCollection<Contrato>>(_contratos.Values
            .Where(c => c.Estado == EstadoContrato.PENDIENTE_CONFIRMACION && _creadoEn[c.Id] < limite)
            .ToList());
}
