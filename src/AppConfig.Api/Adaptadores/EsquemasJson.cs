using System.Text.Json;
using System.Text.RegularExpressions;
using AppConfig.Application.Puertos;
using AppConfig.Domain;
using Json.Schema;

namespace AppConfig.Api.Adaptadores;

/// <summary>Esquemas JSON (borradores 6 a 2020-12). Las referencias a otras URL no se descargan.</summary>
public class EsquemasJson : IEsquemasJson
{
    public void Comprobar(string esquema)
    {
        try
        {
            using var vacio = JsonDocument.Parse("{}");
            Leer(esquema).Evaluate(vacio.RootElement);
        }
        catch (RegexMatchTimeoutException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new DominioException($"Un esquema JSON no es válido: {ex.Message}");
        }
    }

    public bool Cumple(string valor, string esquema)
    {
        try
        {
            using var json = JsonDocument.Parse(valor);
            return Leer(esquema).Evaluate(json.RootElement).IsValid;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    // Registro propio: dos esquemas con el mismo $id no deben chocar.
    private static JsonSchema Leer(string esquema) =>
        JsonSchema.FromText(esquema, new BuildOptions { SchemaRegistry = new SchemaRegistry() });
}
