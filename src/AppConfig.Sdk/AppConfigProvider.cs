using Microsoft.Extensions.Configuration;

namespace AppConfig.Sdk;

public sealed class AppConfigOpciones
{
    public string Url { get; set; } = "";
    public string ApiKey { get; set; } = "";

    /// <summary>Con true, la aplicación arranca aunque AppConfig no responda, y recibe los valores cuando vuelva.</summary>
    public bool Opcional { get; set; }

    /// <summary>Sección donde aparecen los flags: "FeatureFlags:nuevo-checkout".</summary>
    public string SeccionFlags { get; set; } = "FeatureFlags";

    /// <summary>Cada cuánto se pregunta por cambios y se intenta reconectar mientras no hay conexión de eventos.</summary>
    public TimeSpan Sondeo { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Fichero donde guardar, cifrada, la última configuración recibida. Si AppConfig no responde al arrancar, se usa esa. Debe estar en una
    /// carpeta que sobreviva al reinicio: en un contenedor, un volumen.
    /// </summary>
    public string? CopiaLocal { get; set; }

    /// <summary>Se llama al arrancar y cada día cuando a la API key le quedan 30 días o menos.</summary>
    public Action<DateTimeOffset>? AlCaducarPronto { get; set; }

    /// <summary>Recibe los errores en segundo plano, y el del arranque si se ha usado la copia local. Mientras duran, la aplicación sigue con los últimos valores.</summary>
    public Action<Exception>? AlFallar { get; set; }

    /// <summary>Para tests o proxies.</summary>
    public HttpMessageHandler? Handler { get; set; }
}

public static class AppConfigExtensions
{
    /// <summary>
    /// Añade AppConfig como origen de configuración. Los cambios llegan sin reiniciar: léelos con <c>IOptionsMonitor</c>,
    /// <c>IOptionsSnapshot</c> o <c>IConfiguration</c>.
    /// </summary>
    public static IConfigurationBuilder AddAppConfig(this IConfigurationBuilder builder, Action<AppConfigOpciones> configurar)
    {
        var opciones = new AppConfigOpciones();
        configurar(opciones);
        if (!Uri.TryCreate(opciones.Url, UriKind.Absolute, out _))
            throw new ArgumentException("AppConfig: falta la Url o no es válida.");
        if (string.IsNullOrWhiteSpace(opciones.ApiKey))
            throw new ArgumentException("AppConfig: falta la ApiKey.");
        return builder.Add(new Origen(opciones));
    }

    private sealed class Origen(AppConfigOpciones opciones) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => new AppConfigProvider(opciones);
    }
}

public sealed class AppConfigProvider(AppConfigOpciones opciones) : ConfigurationProvider, IDisposable
{
    private readonly AppConfigCliente _cliente = new(new Uri(opciones.Url), opciones.ApiKey, opciones.Handler);
    private readonly CancellationTokenSource _fin = new();
    private string? _etag;
    private static readonly TimeSpan AvisoCaducidad = TimeSpan.FromDays(30);
    private Task? _seguimiento;
    private Timer? _revision;

    public override void Load()
    {
        // La configuración de .NET se carga de forma síncrona; Task.Run evita bloqueos con un contexto de sincronización.
        try
        {
            Task.Run(() => ActualizarAsync(avisar: false)).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (_seguimiento is null && UsarCopia(ex) || opciones.Opcional || _seguimiento is not null)
        {
            Avisar(ex);
        }
        _seguimiento ??= Task.Run(SeguirAsync);
        _revision ??= new Timer(_ => RevisarCaducidad(), null, TimeSpan.Zero, TimeSpan.FromDays(1));
    }

    private bool UsarCopia(Exception fallo)
    {
        if (
            opciones.CopiaLocal is not { Length: > 0 } ruta
            || !Sdk.CopiaLocal.Sustituye(fallo)
            || Sdk.CopiaLocal.Leer(ruta, opciones.ApiKey) is not { } copia
        )
            return false;
        Aplicar(copia);
        return true;
    }

    private void RevisarCaducidad()
    {
        try
        {
            if (_cliente.KeyExpira is { } expira && expira - DateTimeOffset.UtcNow <= AvisoCaducidad)
                opciones.AlCaducarPronto?.Invoke(expira);
        }
        catch (Exception) { }
    }

    private async Task SeguirAsync()
    {
        while (!_fin.IsCancellationRequested)
        {
            try
            {
                await foreach (var etag in _cliente.EscucharAsync(_fin.Token).ConfigureAwait(false))
                    if (etag != _etag)
                        await ActualizarAsync(avisar: true).ConfigureAwait(false);
            }
            catch (Exception ex) when (!_fin.IsCancellationRequested)
            {
                Avisar(ex);
            }
            catch (Exception)
            {
                return;
            }

            try
            {
                await Task.Delay(opciones.Sondeo, _fin.Token).ConfigureAwait(false);
                await ActualizarAsync(avisar: true).ConfigureAwait(false); // Por si un proxy no deja pasar los eventos.
            }
            catch (Exception ex) when (!_fin.IsCancellationRequested)
            {
                Avisar(ex);
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    private async Task ActualizarAsync(bool avisar)
    {
        if (await _cliente.ObtenerAsync(_etag, _fin.Token).ConfigureAwait(false) is not { } nueva)
            return;
        Aplicar(nueva);
        if (opciones.CopiaLocal is { Length: > 0 } ruta)
            try
            {
                Sdk.CopiaLocal.Guardar(ruta, opciones.ApiKey, nueva);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Avisar(ex);
            } // Sin copia se puede seguir.
        if (avisar)
            OnReload();
    }

    private void Aplicar(Instantanea nueva)
    {
        var datos = new Dictionary<string, string?>(nueva.Valores, StringComparer.OrdinalIgnoreCase);
        foreach (var (clave, activo) in nueva.Flags)
            datos[$"{opciones.SeccionFlags}:{clave}"] = activo ? "true" : "false";
        (Data, _etag) = (datos, nueva.Etag);
    }

    // Ni el aviso de un error debe detener el seguimiento.
    private void Avisar(Exception ex)
    {
        try
        {
            opciones.AlFallar?.Invoke(ex);
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        _fin.Cancel();
        _revision?.Dispose();
        _cliente.Dispose();
    }
}
