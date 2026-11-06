using Contratos.Domain.Contratos;
using Contratos.Domain.Shared;

namespace Contratos.Application.Tests.Fakes;

internal static class ContratosDePrueba
{
    public static Servicio Catering(decimal precio = 500m) =>
        Servicio.Crear(TipoServicio.CATERING, "Catering", Money.Crear(precio, "BOB"));

    // S22: contrato de catering recién contratado, a la espera del calendario.
    public static Contrato CateringPendiente(Guid pacienteId, DateOnly inicio, int dias = 15, decimal precio = 500m) =>
        Contrato.ContratarCatering(
            ContratoId.New(), PacienteId.From(pacienteId), Catering(precio), Vigencia.Desde(inicio, dias), inicio);

    // S22: contrato de catering ya confirmado por el calendario (ACTIVO, con factura).
    public static Contrato CateringActivo(Guid pacienteId, DateOnly inicio, int dias = 15)
    {
        var contrato = CateringPendiente(pacienteId, inicio, dias);
        contrato.Confirmar(FacturaId.New());
        contrato.ClearDomainEvents();
        return contrato;
    }
}
