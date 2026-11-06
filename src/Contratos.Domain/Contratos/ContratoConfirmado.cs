using Contratos.Domain.Shared;
using Joseco.DDD.Core.Abstractions;

namespace Contratos.Domain.Contratos;

// S22: fin de la saga de catering. La factura viaja en su propio FacturaEmitida.
public sealed record ContratoConfirmado(
    ContratoId ContratoId,
    PacienteId PacienteId,
    TipoServicio TipoServicio,
    FacturaId FacturaId) : DomainEvent;
