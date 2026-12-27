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

    /// <summary>Recibe los errores en segundo plano. Mientras duran, la aplicación sigue con los últimos valores.</summary>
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
        if (!Uri.TryCreate(opciones.Url, UriKind.Absolute, out _)) throw new ArgumentException("AppConfig: falta la Url o no es válida.");
        if (string.IsNullOrWhiteSpace(opciones.ApiKey)) throw new ArgumentException("AppConfig: falta la ApiKey.");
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
    private Task? _seguimiento;

    public override void Load()
    {
        // La configuración de .NET se carga de forma síncrona; Task.Run evita bloqueos con un contexto de sincronización.
        try { Task.Run(() => ActualizarAsync(avisar: false)).GetAwaiter().GetResult(); }
        catch (Exception ex) when (opciones.Opcional || _seguimiento is not null) { opciones.AlFallar?.Invoke(ex); }
        _seguimiento ??= Task.Run(SeguirAsync);
    }

    private async Task SeguirAsync()
    {
        while (!_fin.IsCancellationRequested)
        {
            try
            {
                await foreach (var etag in _cliente.EscucharAsync(_fin.Token).ConfigureAwait(false))
                    if (etag != _etag) await ActualizarAsync(avisar: true).ConfigureAwait(false);
            }
            catch (Exception ex) when (!_fin.IsCancellationRequested) { Avisar(ex); }
            catch (Exception) { return; }

            try
            {
                await Task.Delay(opciones.Sondeo, _fin.Token).ConfigureAwait(false);
                await ActualizarAsync(avisar: true).ConfigureAwait(false); // Por si un proxy no deja pasar los eventos.
            }
            catch (Exception ex) when (!_fin.IsCancellationRequested) { Avisar(ex); }
            catch (Exception) { return; }
        }
    }

    private async Task ActualizarAsync(bool avisar)
    {
        if (await _cliente.ObtenerAsync(_etag, _fin.Token).ConfigureAwait(false) is not { } nueva) return;
        var datos = new Dictionary<string, string?>(nueva.Valores, StringComparer.OrdinalIgnoreCase);
        foreach (var (clave, activo) in nueva.Flags) datos[$"{opciones.SeccionFlags}:{clave}"] = activo ? "true" : "false";
        (Data, _etag) = (datos, nueva.Etag);
        if (avisar) OnReload();
    }

    // Ni el aviso de un error debe detener el seguimiento.
    private void Avisar(Exception ex)
    {
        try { opciones.AlFallar?.Invoke(ex); }
        catch (Exception) { }
    }

    public void Dispose()
    {
        _fin.Cancel();
        _cliente.Dispose();
    }
}
