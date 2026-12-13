using System.Text.RegularExpressions;

namespace Contratos.Infrastructure.Correlacion;

// H3 (REGLAS-MINIMAS): id de correlación de la operación en curso (petición HTTP, mensaje
// consumido o ejecución de un job). AsyncLocal: fluye por los await y no se filtra entre
// operaciones concurrentes. Lo leen el escritor del outbox y los scopes de log.
public static partial class ContextoDeCorrelacion
{
    public const string Cabecera = "X-Correlation-Id";

    private static readonly AsyncLocal<string?> _actual = new();

    public static string? Actual => _actual.Value;

    // Establece el id hasta el Dispose, que restaura el anterior.
    public static IDisposable Establecer(string id)
    {
        var anterior = _actual.Value;
        _actual.Value = id;
        return new Restaurador(anterior);
    }

    public static bool EsValido(string? valor) => valor is not null && Formato().IsMatch(valor);

    public static string Nuevo() => Guid.NewGuid().ToString("N");

    public static string ValidoONuevo(string? valor) => EsValido(valor) ? valor! : Nuevo();

    // \z y no $: $ acepta un salto de línea final.
    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}\z")]
    private static partial Regex Formato();

    private sealed class Restaurador(string? anterior) : IDisposable
    {
        private bool _liberado;

        public void Dispose()
        {
            if (_liberado)
                return;
            _actual.Value = anterior;
            _liberado = true;
        }
    }
}
