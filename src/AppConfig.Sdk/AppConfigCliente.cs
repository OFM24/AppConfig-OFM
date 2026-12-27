using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AppConfig.Sdk;

/// <param name="Etag">Versión recibida, para pedir después solo si hay cambios.</param>
/// <param name="Valores">Con claves al estilo de .NET: los objetos JSON se aplanan con ":".</param>
public sealed record Instantanea(string Proyecto, string Entorno, string Etag, IReadOnlyDictionary<string, string?> Valores, IReadOnlyDictionary<string, bool> Flags);

/// <summary>Cliente de solo lectura de la API de AppConfig.</summary>
public sealed class AppConfigCliente : IDisposable
{
    // El servidor da señales cada 15 segundos: pasado este tiempo, la conexión está muerta aunque nadie la haya cerrado.
    private static readonly TimeSpan SilencioMaximo = TimeSpan.FromSeconds(45);
    private readonly HttpClient _http;

    public AppConfigCliente(Uri url, string apiKey, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = new Uri(url.ToString().TrimEnd('/') + "/");
        _http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    /// <summary>Devuelve null si nada ha cambiado desde <paramref name="etag"/>.</summary>
    public async Task<Instantanea?> ObtenerAsync(string? etag = null, CancellationToken ct = default)
    {
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "api/v1/config");
        if (etag is not null) peticion.Headers.IfNoneMatch.Add(new EntityTagHeaderValue($"\"{etag}\""));
        using var respuesta = await _http.SendAsync(peticion, ct).ConfigureAwait(false);
        if (respuesta.StatusCode == HttpStatusCode.NotModified) return null;
        respuesta.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var raiz = json.RootElement;
        var valores = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var valor in raiz.GetProperty("valores").EnumerateObject()) Aplanar(valor.Name, valor.Value, valores);
        return new Instantanea(raiz.GetProperty("proyecto").GetString()!, raiz.GetProperty("entorno").GetString()!, respuesta.Headers.ETag?.Tag.Trim('"') ?? "",
            valores, raiz.GetProperty("flags").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetBoolean(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Etag de la configuración al conectar y cada vez que cambia. Termina si el servidor cierra la conexión.</summary>
    public async IAsyncEnumerable<string> EscucharAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "api/v1/config/stream");
        peticion.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var respuesta = await _http.SendAsync(peticion, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        respuesta.EnsureSuccessStatusCode();
        using var lector = new StreamReader(await respuesta.Content.ReadAsStreamAsync(ct).ConfigureAwait(false));
        using var silencio = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            silencio.CancelAfter(SilencioMaximo);
            if (await lector.ReadLineAsync(silencio.Token).ConfigureAwait(false) is not { } linea) yield break;
            if (!linea.StartsWith("data: ", StringComparison.Ordinal)) continue;
            using var json = JsonDocument.Parse(linea[6..]);
            yield return json.RootElement.GetProperty("etag").GetString()!;
        }
    }

    public void Dispose() => _http.Dispose();

    private static void Aplanar(string clave, JsonElement valor, Dictionary<string, string?> destino)
    {
        switch (valor.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var hijo in valor.EnumerateObject()) Aplanar($"{clave}:{hijo.Name}", hijo.Value, destino);
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var hijo in valor.EnumerateArray()) Aplanar($"{clave}:{i++}", hijo, destino);
                break;
            default:
                destino[clave] = valor.ValueKind == JsonValueKind.Null ? null : valor.ToString();
                break;
        }
    }
}
