using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Contratos.Application.Integracion.Manejadores;

// M7: cada evento conserva el estilo de su productor (los .NET publican camelCase con enums
// como string, los Python snake_case) y el consumidor tolera los dos. Las claves snake_case se
// pasan a camelCase antes de deserializar, así un mismo record lee cualquiera de los estilos.
internal static class JsonEntrante
{
    private static readonly JsonSerializerOptions Opciones = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // Un payload que no se puede leer es un incumplimiento de contrato: el
    // consumidor lo manda a la DLQ en vez de reintentarlo.
    public static T Leer<T>(string json)
    {
        var nodo = JsonNode.Parse(json)
            ?? throw new JsonException($"Payload vacío para {typeof(T).Name}.");
        return Normalizar(nodo)!.Deserialize<T>(Opciones)
            ?? throw new JsonException($"Payload vacío para {typeof(T).Name}.");
    }

    // Un identificador obligatorio ausente o vacío también incumple el contrato.
    public static Guid Requerido(Guid? valor, string campo) =>
        valor is { } id && id != Guid.Empty
            ? id
            : throw new JsonException($"El campo obligatorio '{campo}' falta o está vacío.");

    private static JsonNode? Normalizar(JsonNode? nodo) => nodo switch
    {
        JsonObject objeto => NormalizarObjeto(objeto),
        JsonArray arreglo => new JsonArray(arreglo.Select(item => Normalizar(item?.DeepClone())).ToArray()),
        _ => nodo
    };

    private static JsonObject NormalizarObjeto(JsonObject objeto)
    {
        var resultado = new JsonObject();
        foreach (var (clave, valor) in objeto)
        {
            // Si llegaran las dos formas de una misma clave, gana la primera.
            resultado.TryAdd(ACamelCase(clave), Normalizar(valor?.DeepClone()));
        }
        return resultado;
    }

    private static string ACamelCase(string clave)
    {
        if (!clave.Contains('_'))
            return clave;

        var partes = clave.Split('_', StringSplitOptions.RemoveEmptyEntries);
        var texto = new StringBuilder(partes.Length == 0 ? clave : partes[0]);
        foreach (var parte in partes.Skip(1))
            texto.Append(char.ToUpperInvariant(parte[0])).Append(parte.AsSpan(1));
        return texto.ToString();
    }
}
