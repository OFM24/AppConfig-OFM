using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AppConfig.Api.Tests;

[Collection(Coleccion.Nombre)]
public class ContratoTests(ApiFactory api)
{
    /// <summary>Si falla, la API ha cambiado y el panel no: ejecuta el test con ACTUALIZAR_CONTRATO=1 y después «npm run tipos-api» en web.</summary>
    [Fact]
    public async Task El_panel_conoce_el_contrato_actual()
    {
        var actual =
            JsonNode
                .Parse(await api.Anonimo().GetStringAsync("/contrato.json"))!
                .ToJsonString(new JsonSerializerOptions { WriteIndented = true })
                .ReplaceLineEndings("\n") + "\n";
        var fichero = Path.Combine(Path.GetDirectoryName(Aqui())!, "..", "..", "web", "openapi.json");
        if (Environment.GetEnvironmentVariable("ACTUALIZAR_CONTRATO") == "1")
            await File.WriteAllTextAsync(fichero, actual);
        Assert.Equal((await File.ReadAllTextAsync(fichero)).ReplaceLineEndings("\n"), actual);
    }

    private static string Aqui([CallerFilePath] string ruta = "") => ruta;
}
