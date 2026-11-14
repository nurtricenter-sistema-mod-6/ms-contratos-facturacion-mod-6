using System.Security.Claims;

namespace Contratos.WebApi.Seguridad;

// S4 (REGLAS-MINIMAS): con rol paciente, el recurso solo es accesible si el claim paciente_id
// que emite el Gateway es el paciente pedido. Sin claim, o con un claim ilegible, no hay acceso.
public static class Pertenencia
{
    public const string ClaimPacienteId = "paciente_id";

    public static bool PuedeAcceder(ClaimsPrincipal usuario, Guid pacienteId)
    {
        if (usuario.IsInRole("admin"))
            return true;

        return usuario.IsInRole("paciente")
            && Guid.TryParse(usuario.FindFirst(ClaimPacienteId)?.Value, out var propio)
            && propio == pacienteId;
    }
}
