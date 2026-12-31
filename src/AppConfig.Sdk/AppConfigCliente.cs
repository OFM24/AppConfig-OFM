using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AppConfig.Sdk;

/// <param name="Etag">Versión recibida, para pedir después solo si hay cambios.</param>
/// <param name="Valores">Con claves al estilo de .NET: los objetos JSON se aplanan con ":".</param>
public sealed record Instantanea(
    string Proyecto,
    string Entorno,
    string Etag,
    IReadOnlyDictionary<string, string?> Valores,
    IReadOnlyDictionary<string, bool> Flags
)
{
    /// <summary>Respuesta original, para la copia local.</summary>
    internal string Json { get; init; } = "";
}

/// <param name="Tipo">Texto, Numero, Json, Flag o Secreto.</param>
/// <param name="Valor">Null la quita: vuelve a valer la de base, si existe.</param>
public sealed record CambioConfiguracion(string Clave, string Tipo, string? Valor);

/// <param name="Propuesta">El entorno necesita aprobación: el cambio espera a que otra persona lo revise.</param>
public sealed record ResultadoPublicacion(int Version, Guid? Propuesta);

/// <summary>Cliente de la API de AppConfig.</summary>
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

    /// <summary>Cuándo caduca la API key, según la última respuesta. Null si no caduca o aún no se sabe.</summary>
    public DateTimeOffset? KeyExpira { get; private set; }

    /// <summary>Publica cambios. Necesita una API key de escritura.</summary>
    /// <exception cref="InvalidOperationException">AppConfig los ha rechazado. El mensaje dice por qué.</exception>
    public async Task<ResultadoPublicacion> PublicarAsync(
        IEnumerable<CambioConfiguracion> cambios,
        string? comentario = null,
        CancellationToken ct = default
    )
    {
        var cuerpo = JsonSerializer.Serialize(
            new
            {
                comentario,
                cambios = cambios.Select(c =>
                    c.Valor is null
                        ? (object)new { clave = c.Clave, quitar = true }
                        : new
                        {
                            clave = c.Clave,
                            tipo = c.Tipo,
                            valor = c.Valor,
                        }
                ),
            }
        );
        using var contenido = new StringContent(cuerpo, System.Text.Encoding.UTF8, "application/json");
        using var respuesta = await _http.PostAsync("api/v1/config", contenido, ct).ConfigureAwait(false);
        var texto = await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (respuesta.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Conflict)
            throw new InvalidOperationException(Detalle(texto) ?? $"AppConfig ha respondido {(int)respuesta.StatusCode}.");
        respuesta.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(texto);
        var propuesta = json.RootElement.GetProperty("propuesta");
        return new(
            json.RootElement.GetProperty("version").GetInt32(),
            propuesta.ValueKind == JsonValueKind.Null ? null : propuesta.GetGuid()
        );
    }

    private static string? Detalle(string problema)
    {
        try
        {
            using var json = JsonDocument.Parse(problema);
            return json.RootElement.TryGetProperty("detail", out var detalle) ? detalle.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Devuelve null si nada ha cambiado desde <paramref name="etag"/>.</summary>
    public async Task<Instantanea?> ObtenerAsync(string? etag = null, CancellationToken ct = default)
    {
        using var peticion = new HttpRequestMessage(HttpMethod.Get, "api/v1/config");
        if (etag is not null)
            peticion.Headers.IfNoneMatch.Add(new EntityTagHeaderValue($"\"{etag}\""));
        using var respuesta = await _http.SendAsync(peticion, ct).ConfigureAwait(false);
        if (
            respuesta.Headers.TryGetValues("X-AppConfig-Key-Expira", out var expira)
            && DateTimeOffset.TryParse(expira.First(), CultureInfo.InvariantCulture, out var fecha)
        )
            KeyExpira = fecha;
        if (respuesta.StatusCode == HttpStatusCode.NotModified)
            return null;
        respuesta.EnsureSuccessStatusCode();
        return Interpretar(
            await respuesta.Content.ReadAsStringAsync(ct).ConfigureAwait(false),
            respuesta.Headers.ETag?.Tag.Trim('"') ?? ""
        );
    }

    internal static Instantanea Interpretar(string respuesta, string etag)
    {
        using var json = JsonDocument.Parse(respuesta);
        var raiz = json.RootElement;
        var valores = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var valor in raiz.GetProperty("valores").EnumerateObject())
            Aplanar(valor.Name, valor.Value, valores);
        return new Instantanea(
            raiz.GetProperty("proyecto").GetString()!,
            raiz.GetProperty("entorno").GetString()!,
            etag,
            valores,
            raiz.GetProperty("flags")
                .EnumerateObject()
                .ToDictionary(f => f.Name, f => f.Value.GetBoolean(), StringComparer.OrdinalIgnoreCase)
        )
        {
            Json = respuesta,
        };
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
            if (await lector.ReadLineAsync(silencio.Token).ConfigureAwait(false) is not { } linea)
                yield break;
            if (!linea.StartsWith("data: ", StringComparison.Ordinal))
                continue;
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
                foreach (var hijo in valor.EnumerateObject())
                    Aplanar($"{clave}:{hijo.Name}", hijo.Value, destino);
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var hijo in valor.EnumerateArray())
                    Aplanar($"{clave}:{i++}", hijo, destino);
                break;
            default:
                destino[clave] = valor.ValueKind == JsonValueKind.Null ? null : valor.ToString();
                break;
        }
    }
}
