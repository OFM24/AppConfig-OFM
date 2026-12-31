using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AppConfig.Api.Seguridad;
using AppConfig.Application;
using AppConfig.Domain;
using Microsoft.Net.Http.Headers;

namespace AppConfig.Api.Endpoints;

/// <summary>Evaluación de flags con OFREP, el protocolo de OpenFeature: lo entienden sus SDK en cualquier lenguaje.</summary>
public static class OfrepEndpoints
{
    private record Peticion(Dictionary<string, JsonElement>? Context = null);

    public static void MapOfrep(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/ofrep/v1/evaluate/flags").RequireAuthorization(Esquemas.ApiKeyFlags);
        grupo.MapPost("/{clave}", UnoAsync);
        grupo.MapPost("/", TodosAsync);
    }

    private static async Task<IResult> UnoAsync(string clave, HttpContext http, ConsumirConfiguracion casos)
    {
        if (await LeerAsync(http) is not { } contexto)
            return Results.Json(new { Key = clave, ErrorCode = "PARSE_ERROR" }, statusCode: StatusCodes.Status400BadRequest);
        var (_, flags) = await casos.EvaluarFlagsAsync(
            http.User.Entorno(),
            clave,
            contexto.Usuario,
            contexto.Atributos,
            http.RequestAborted
        );
        if (flags.Count == 0)
            return Results.Json(new { Key = clave, ErrorCode = "FLAG_NOT_FOUND" }, statusCode: StatusCodes.Status404NotFound);
        return Results.Json(
            Ver(flags[0], clave),
            statusCode: flags[0].Resultado is null ? StatusCodes.Status400BadRequest : StatusCodes.Status200OK
        );
    }

    private static async Task<IResult> TodosAsync(HttpContext http, ConsumirConfiguracion casos)
    {
        if (await LeerAsync(http) is not { } contexto)
            return Results.Json(new { ErrorCode = "PARSE_ERROR" }, statusCode: StatusCodes.Status400BadRequest);
        var (etiqueta, flags) = await casos.EvaluarFlagsAsync(
            http.User.Entorno(),
            null,
            contexto.Usuario,
            contexto.Atributos,
            http.RequestAborted
        );
        // El resultado depende también de quién pregunta.
        var quien = JsonSerializer.Serialize(
            new { contexto.Usuario, Atributos = contexto.Atributos.OrderBy(a => a.Key, StringComparer.Ordinal) }
        );
        var etag = new EntityTagHeaderValue(
            $"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(etiqueta + quien)))[..32]}\""
        );
        http.Response.Headers.ETag = etag.ToString();
        return http.Request.GetTypedHeaders().IfNoneMatch.Any(e => e.Compare(etag, useStrongComparison: false))
            ? Results.StatusCode(StatusCodes.Status304NotModified)
            : Results.Json(new { Flags = flags.Select(f => Ver(f, f.Clave)) });
    }

    private static object Ver(FlagEvaluado flag, string clave) =>
        flag.Resultado is not { } r
            ? new
            {
                Key = clave,
                ErrorCode = "TARGETING_KEY_MISSING",
                ErrorDetails = "El flag se reparte por porcentaje: envía targetingKey.",
            }
            : new
            {
                Key = clave,
                Value = r.Valor,
                Variant = r.Valor ? "on" : "off",
                Reason = r.Motivo switch
                {
                    MotivoFlag.Segmento => "TARGETING_MATCH",
                    MotivoFlag.Porcentaje => "SPLIT",
                    _ => "STATIC",
                },
            };

    private static async Task<(string? Usuario, Dictionary<string, string> Atributos)?> LeerAsync(HttpContext http)
    {
        try
        {
            var peticion = http.Request.ContentLength == 0 ? null : await http.Request.ReadFromJsonAsync<Peticion>(http.RequestAborted);
            var atributos = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (nombre, valor) in peticion?.Context ?? [])
                if (valor.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    atributos[nombre] = valor.ToString();
                else if (valor.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    atributos[nombre] = valor.GetBoolean() ? "true" : "false";
            return (atributos.GetValueOrDefault("targetingKey"), atributos);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
