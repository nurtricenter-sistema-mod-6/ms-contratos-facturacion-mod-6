using System.Text.Json;

namespace Contratos.WebApi.Middleware;

// DESIGN.md §13.4 (REGLAS-MINIMAS D2, S19): el único que escribe el cuerpo de
// error {codigo, mensaje}.
public static class RespuestasDeError
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static async Task EscribirAsync(HttpResponse response, int statusCode, string codigo, string mensaje)
    {
        response.StatusCode = statusCode;
        response.ContentType = "application/json";
        await response.WriteAsync(JsonSerializer.Serialize(new { codigo, mensaje }, SerializerOptions));
    }

    public static Task EscribirAsync(HttpResponse response, ErrorGenerico error) =>
        EscribirAsync(response, error.Status, error.Codigo, error.Mensaje);

    // Para un controlador o una fábrica de MVC que devuelve un IActionResult.
    public static Microsoft.AspNetCore.Mvc.ObjectResult ComoResultado(ErrorGenerico error) =>
        new(new { codigo = error.Codigo, mensaje = error.Mensaje }) { StatusCode = error.Status };
}
