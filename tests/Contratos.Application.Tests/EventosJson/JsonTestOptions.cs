using System.Text.Json;
using System.Text.Json.Serialization;

namespace Contratos.Application.Tests.EventosJson;

// DESIGN.md §9: los enums viajan como string en mayúsculas, nunca como
// ordinal. En producción JsonStringEnumConverter se registra en Program.cs y
// en el publicador del outbox; aquí se replica esa configuración
// para probar el contrato tal como viaja realmente.
internal static class JsonTestOptions
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // Python producers publish snake_case (M7). Reads the inbound contract in its original style;
    // JsonEntrante (internal) accepts both styles, covered by Integracion/EstiloDeNombresM7Tests.
    public static readonly JsonSerializerOptions SnakeCase = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter() },
    };
}
