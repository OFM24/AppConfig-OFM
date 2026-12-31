using System.Text.Json.Nodes;
using AppConfig.Api.Seguridad;
using AppConfig.Application;
using AppConfig.Application.Puertos;
using AppConfig.Domain;
using Microsoft.Net.Http.Headers;

namespace AppConfig.Api.Endpoints;

/// <summary>API de las aplicaciones, con API key.</summary>
public static class ConsumoEndpoints
{
    /// <summary>
    /// Cada cuánto se consulta la base de datos en una conexión abierta. Cubre los cambios hechos desde otra instancia
    /// y las claves caducadas, y mantiene viva la conexión a través de los proxies.
    /// </summary>
    private static readonly TimeSpan Latido = TimeSpan.FromSeconds(15);

    /// <summary>Fecha en que caduca la API key, para que la aplicación pueda avisar antes.</summary>
    public const string CabeceraCaducidad = "X-AppConfig-Key-Expira";

    private record Publicacion(List<CambioPedido> Cambios, int? VersionEsperada = null, string? Comentario = null);

    public static void MapConsumo(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/api/v1/config");
        grupo.MapGet("/", ObtenerAsync).RequireAuthorization(Esquemas.ApiKey);
        grupo.MapGet("/stream", EscucharAsync).RequireAuthorization(Esquemas.ApiKeyFlags); // Solo avisa: no lleva valores.
        grupo
            .MapPost("/", async (Publicacion p, HttpContext http, ConsumirConfiguracion casos) =>
                await casos.PublicarAsync(
                    http.User.Entorno(),
                    http.User.Id(),
                    p.VersionEsperada,
                    p.Cambios,
                    p.Comentario,
                    http.RequestAborted
                )
            )
            .RequireAuthorization(Esquemas.ApiKeyEscritura);
    }

    private static async Task<IResult> ObtenerAsync(HttpContext http, ConsumirConfiguracion casos)
    {
        var entorno = http.User.Entorno();
        var (_, etiqueta) = await casos.EstadoAsync(entorno, http.RequestAborted);
        http.Response.Headers.CacheControl = "private, no-cache"; // Se puede guardar, pero hay que preguntar antes de usarla.
        if (http.User.FindFirst(System.Security.Claims.ClaimTypes.Expiration)?.Value is { Length: > 0 } expira)
            http.Response.Headers[CabeceraCaducidad] = expira;
        http.Response.Headers.Vary = "X-Api-Key, Authorization";
        if (
            http
                .Request.GetTypedHeaders()
                .IfNoneMatch.Any(e =>
                    e.Compare(new EntityTagHeaderValue($"\"{etiqueta}\""), useStrongComparison: false) || e.Equals(EntityTagHeaderValue.Any)
                )
        )
        {
            http.Response.Headers.ETag = $"\"{etiqueta}\"";
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }
        var configuracion = await casos.ObtenerAsync(entorno, http.User.Id(), http.RequestAborted);
        http.Response.Headers.ETag = $"\"{configuracion.Etiqueta}\"";
        return Results.Json(
            new
            {
                configuracion.Proyecto,
                configuracion.Entorno,
                Valores = Objeto(configuracion.Valores.Where(v => v.Tipo != TipoEntrada.Flag)),
                Flags = Objeto(configuracion.Valores.Where(v => v.Tipo == TipoEntrada.Flag)),
            }
        );
    }

    /// <summary>Server-Sent Events. Avisa de que hay cambios, sin incluirlos: la aplicación los pide después con su ETag.</summary>
    private static async Task EscucharAsync(
        HttpContext http,
        IServiceScopeFactory ambitos,
        INotificadorCambios notificador,
        IHostApplicationLifetime vida
    )
    {
        using var fin = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, vida.ApplicationStopping);
        var (entorno, key) = (http.User.Entorno(), http.User.Id());
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Accel-Buffering"] = "no"; // nginx retendría los eventos.
        string? enviada = null;
        Guid? proyecto = null;
        try
        {
            while (true)
            {
                var aviso = proyecto is { } id ? notificador.EsperarAsync(id) : Task.CompletedTask;
                string etiqueta;
                // Ámbito nuevo en cada vuelta: la conexión dura horas y no debe retener una de la base de datos ni datos viejos.
                await using (var ambito = ambitos.CreateAsyncScope())
                {
                    var casos = ambito.ServiceProvider.GetRequiredService<ConsumirConfiguracion>();
                    if (!await casos.SigueVigenteAsync(key, fin.Token))
                        return;
                    (proyecto, etiqueta) = await casos.EstadoAsync(entorno, fin.Token);
                }
                if (etiqueta != enviada)
                    await http.Response.WriteAsync($"event: cambio\ndata: {{\"etag\":\"{etiqueta}\"}}\n\n", fin.Token);
                else
                    await http.Response.WriteAsync(": latido\n\n", fin.Token);
                enviada = etiqueta;
                await http.Response.Body.FlushAsync(fin.Token);
                // La primera vuelta aún no sabía qué proyecto escuchar: se repite enseguida para no perder nada entre medias.
                try
                {
                    await aviso.WaitAsync(Latido, fin.Token);
                }
                catch (TimeoutException) { }
            }
        }
        catch (OperationCanceledException) when (fin.IsCancellationRequested) { } // Se ha ido el cliente o se apaga el servidor.
        catch (NoEncontradoException) { } // Han borrado el proyecto.
    }

    private static JsonObject Objeto(IEnumerable<ValorResuelto> valores) =>
        new(valores.Select(v => KeyValuePair.Create(v.Clave, Valor(v))));

    private static JsonNode? Valor(ValorResuelto v) =>
        v.Tipo switch
        {
            TipoEntrada.Texto or TipoEntrada.Secreto => JsonValue.Create(v.Valor),
            TipoEntrada.Flag => JsonValue.Create(ConsumirConfiguracion.ParaTodos(v)),
            _ => JsonNode.Parse(v.Valor),
        };
}
