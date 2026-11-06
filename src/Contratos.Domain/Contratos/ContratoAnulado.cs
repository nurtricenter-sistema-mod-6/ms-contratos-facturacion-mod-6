using Contratos.Domain.Shared;
using Joseco.DDD.Core.Abstractions;

namespace Contratos.Domain.Contratos;

// S22: compensación de la saga de catering (calendario rechazado o sin respuesta a tiempo).
public sealed record ContratoAnulado(
    ContratoId ContratoId,
    PacienteId PacienteId,
    TipoServicio TipoServicio,
    MotivoAnulacion Motivo,
    string Descripcion) : DomainEvent;
