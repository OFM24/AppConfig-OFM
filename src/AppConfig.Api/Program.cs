using System.Net;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using AppConfig.Api;
using AppConfig.Api.Adaptadores;
using AppConfig.Api.Endpoints;
using AppConfig.Api.Seguridad;
using AppConfig.Application;
using AppConfig.Application.Puertos;
using AppConfig.MySql;
using AppConfig.MySql.Migrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
// Secretos de Docker o Kubernetes montados como ficheros, por ejemplo /run/secrets/AppConfig__ClaveMaestra.
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
var servicios = builder.Services;

servicios.AddOptions<AppConfigOptions>().BindConfiguration("AppConfig").ValidateDataAnnotations().ValidateOnStart();
var opciones = builder.Configuration.GetSection("AppConfig").Get<AppConfigOptions>() ?? new();
builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = 4 * 1024 * 1024;
});

servicios.AddAppConfigMySql(builder.Configuration);
servicios.AddAppConfigApplication();
servicios.AddSingleton<ICifrador, CifradorAesGcm>();
servicios.AddSingleton<IHasherPassword, HasherPassword>();
servicios.AddSingleton<INotificadorCambios, NotificadorCambios>();

servicios.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, SesionHandler>(Esquemas.Sesion, null)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyHandler>(Esquemas.ApiKey, null);
var autorizacion = servicios.AddAuthorizationBuilder();
foreach (var esquema in new[] { Esquemas.Sesion, Esquemas.ApiKey })
    autorizacion.AddPolicy(esquema, p => p.AddAuthenticationSchemes(esquema).RequireAuthenticatedUser());

servicios.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(GestionEndpoints.LimiteLogin, http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new() { PermitLimit = opciones.LoginsPorMinuto, Window = TimeSpan.FromMinutes(1) }));
});
if (opciones.Proxies.Count > 0)
    servicios.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = null; // Recorre la cadena mientras cada salto sea un proxy conocido.
        o.KnownNetworks.Clear();
        o.KnownProxies.Clear();
        foreach (var texto in opciones.Proxies)
        {
            var red = System.Net.IPNetwork.Parse(texto.Contains('/') ? texto : $"{texto}/{(IPAddress.Parse(texto).GetAddressBytes().Length * 8)}");
            o.KnownNetworks.Add(new(red.BaseAddress, red.PrefixLength));
        }
    });

servicios.AddProblemDetails();
servicios.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    // Un cuerpo al que le faltan datos obligatorios se rechaza con un 400.
    o.SerializerOptions.RespectNullableAnnotations = true;
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
});
servicios.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false); // Igual en Development que en producción.

var app = builder.Build();
app.Services.GetRequiredService<ICifrador>(); // Una clave maestra mal puesta debe fallar al arrancar, no al leer el primer secreto.
await InicializarAsync(app);

if (opciones.Proxies.Count > 0) app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use((http, siguiente) =>
{
    var cabeceras = http.Response.Headers;
    cabeceras.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    cabeceras.XContentTypeOptions = "nosniff";
    cabeceras["Referrer-Policy"] = "no-referrer";
    cabeceras.CacheControl = http.Request.Path.StartsWithSegments("/api") ? "no-store" : "no-cache";
    return siguiente(http);
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<ErroresDominio>();
app.MapGestion();
app.MapConsumo();
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live", new() { Predicate = _ => false }); // El proceso responde, sin mirar la BD.
app.Run();

static async Task InicializarAsync(WebApplication app)
{
    await using var ambito = app.Services.CreateAsyncScope();
    var bd = ambito.ServiceProvider.GetRequiredService<DataBaseInitializer>();
    // Si arrancan varias instancias a la vez, lo hace una y las demás esperan.
    await bd.EnExclusivaAsync(async () =>
    {
        if (ambito.ServiceProvider.GetRequiredService<IOptions<AppConfigOptions>>().Value.AplicarMigraciones) bd.Aplicar();
        var usuarios = ambito.ServiceProvider.GetRequiredService<GestionUsuarios>();
        if (await usuarios.HayAdministradorAsync()) return;
        if (app.Configuration["APPCONFIG_ADMIN_USER"] is { Length: > 0 } nombre && app.Configuration["APPCONFIG_ADMIN_PASSWORD"] is { Length: > 0 } password)
        {
            await usuarios.PrimerAdministradorAsync(nombre, password);
            app.Logger.LogInformation("Primer administrador creado.");
        }
        else app.Logger.LogWarning("No hay administradores. Define APPCONFIG_ADMIN_USER y APPCONFIG_ADMIN_PASSWORD para crear el primero.");
    });
}

public partial class Program;
