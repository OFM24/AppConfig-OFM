using System.Security.Claims;
using AppConfig.Api.Adaptadores;
using AppConfig.Application;
using AppConfig.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AppConfig.Api.Seguridad;

/// <summary>Entrada con un proveedor OpenID Connect, como SSO-OFM. Solo confirma quién es: los permisos se dan aquí.</summary>
public static class AccesoSso
{
    public const string Esquema = "Sso";
    private const string Vincular = "vincular";

    public static void AddSso(this AuthenticationBuilder autenticacion, AppConfigOptions opciones, bool desarrollo) =>
        autenticacion.AddOpenIdConnect(Esquema, o =>
        {
            o.Authority = opciones.Sso!.Autoridad;
            o.ClientId = opciones.Sso.ClientId;
            o.ClientSecret = opciones.Sso.ClientSecret;
            o.RequireHttpsMetadata = !desarrollo;
            o.CallbackPath = "/api/sso/vuelta";
            o.SignInScheme = Esquemas.Sesion; // No llega a usarse: la sesión se abre en OnTicketReceived.
            o.ResponseType = OpenIdConnectResponseType.Code;
            o.ResponseMode = OpenIdConnectResponseMode.Query; // Así bastan cookies SameSite=Lax.
            o.MapInboundClaims = false;
            o.Scope.Clear();
            o.Scope.Add("openid");
            o.Scope.Add("profile");
            o.DataProtectionProvider = ProtectorMaestro.Crear(opciones.ClaveMaestra);
            foreach (var cookie in new[] { o.CorrelationCookie, o.NonceCookie })
            {
                cookie.SameSite = SameSiteMode.Lax;
                cookie.SecurePolicy = desarrollo ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            }
            // ASP.NET no exige firma en el token que llega directo del SSO: se fía del TLS. Aquí se comprueba siempre.
            o.Events.OnTokenResponseReceived = async contexto =>
            {
                var (token, sso, ct) = (contexto.TokenEndpointResponse.IdToken, contexto.Options, contexto.HttpContext.RequestAborted);
                var resultado = await ValidarAsync(token, sso, ct);
                if (!resultado.IsValid && resultado.Exception is SecurityTokenSignatureKeyNotFoundException)
                {
                    sso.ConfigurationManager!.RequestRefresh(); // El SSO puede haber cambiado de clave.
                    resultado = await ValidarAsync(token, sso, ct);
                }
                if (!resultado.IsValid)
                    contexto.Fail("El token de identidad no es válido.");
            };
            o.Events.OnTicketReceived = RecibirAsync;
            o.Events.OnRemoteFailure = contexto =>
            {
                contexto
                    .HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(AccesoSso))
                    .LogWarning(contexto.Failure, "Ha fallado el acceso con el SSO.");
                contexto.Response.Redirect("/#/acceso/sso-error");
                contexto.HandleResponse();
                return Task.CompletedTask;
            };
        });

    private static async Task<TokenValidationResult> ValidarAsync(string token, OpenIdConnectOptions sso, CancellationToken ct)
    {
        var configuracion = await sso.ConfigurationManager!.GetConfigurationAsync(ct);
        return await new JsonWebTokenHandler().ValidateTokenAsync(
            token,
            new TokenValidationParameters
            {
                ValidIssuer = configuracion.Issuer,
                ValidAudience = sso.ClientId,
                IssuerSigningKeys = configuracion.SigningKeys,
                ValidAlgorithms = ["RS256", "RS384", "RS512", "PS256", "PS384", "PS512", "ES256", "ES384", "ES512"], // Solo con clave pública.
            }
        );
    }

    public static void MapSso(this IEndpointRouteBuilder app, bool activo)
    {
        app.MapGet("/api/opciones", () => new { Sso = activo });
        if (!activo)
            return;
        app.MapGet("/api/sso/entrar", (HttpContext http) => IrAsync(http, null));
        // La cookie de sesión es Strict: otro sitio no puede iniciar el vínculo en nombre de nadie.
        app.MapGet("/api/sso/vincular", (HttpContext http) => IrAsync(http, http.User.Id())).RequireAuthorization(Esquemas.Sesion);
    }

    private static async Task IrAsync(HttpContext http, Guid? vincular)
    {
        var propiedades = new AuthenticationProperties { RedirectUri = "/" };
        if (vincular is { } id)
            propiedades.Items[Vincular] = id.ToString();
        try
        {
            await http.ChallengeAsync(Esquema, propiedades);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException && !http.Response.HasStarted)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AccesoSso)).LogWarning(ex, "El SSO no responde.");
            http.Response.Redirect("/#/acceso/sso-error");
        }
    }

    private static async Task RecibirAsync(TicketReceivedContext contexto)
    {
        contexto.HandleResponse();
        var http = contexto.HttpContext;
        var servicios = http.RequestServices;
        var opciones = servicios.GetRequiredService<Microsoft.Extensions.Options.IOptions<AppConfigOptions>>().Value.Sso!;
        var persona = contexto.Principal!;
        try
        {
            var ssoId = persona.FindFirstValue("sub") ?? throw new AccesoDenegadoException("El SSO no ha enviado el identificador.");
            if (contexto.Properties?.Items.TryGetValue(Vincular, out var id) == true)
            {
                await servicios.GetRequiredService<VinculoSso>().VincularAsync(Guid.Parse(id!), ssoId, http.RequestAborted);
                http.Response.Redirect("/#/cuenta");
                return;
            }
            var acceso = await servicios
                .GetRequiredService<Sesiones>()
                .IniciarSsoAsync(
                    ssoId,
                    persona.FindFirstValue("name") ?? persona.FindFirstValue("preferred_username"),
                    opciones.CrearCuentas,
                    Galletas.Navegador(http),
                    http.RequestAborted
                );
            Galletas.Poner(http, acceso);
            http.Response.Redirect(acceso.Pendiente ? "/#/acceso/codigo" : "/");
        }
        catch (AccesoDenegadoException)
        {
            http.Response.Redirect("/#/acceso/sso-sin-cuenta");
        }
        catch (ConflictoException)
        {
            http.Response.Redirect("/#/acceso/sso-ocupado");
        }
    }
}

/// <summary>Cookies del panel. Ninguna es accesible desde JavaScript ni se envía desde otros sitios.</summary>
public static class Galletas
{
    private const string Pendiente = Esquemas.Cookie + "-2fa",
        DeNavegador = Esquemas.Cookie + "-navegador";

    public static string? Navegador(HttpContext http) => http.Request.Cookies[DeNavegador];

    public static string? PendienteDe(HttpContext http) => http.Request.Cookies[Pendiente];

    public static void Poner(HttpContext http, AccesoConcedido acceso)
    {
        if (acceso.Pendiente)
        {
            http.Response.Cookies.Append(Pendiente, acceso.Valor, Opciones(http, Sesion.VigenciaPendiente));
            return;
        }
        http.Response.Cookies.Append(Esquemas.Cookie, acceso.Valor, Opciones(http, Sesion.Vigencia));
        http.Response.Cookies.Delete(Pendiente, Opciones(http, null));
        if (acceso.Dispositivo is not null)
            http.Response.Cookies.Append(DeNavegador, acceso.Dispositivo, Opciones(http, Dispositivo.Vigencia));
    }

    public static void QuitarSesion(HttpContext http) => http.Response.Cookies.Delete(Esquemas.Cookie, Opciones(http, null));

    private static CookieOptions Opciones(HttpContext http, TimeSpan? vigencia) =>
        new()
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = !http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment(),
            Path = "/",
            MaxAge = vigencia,
        };
}
