using System.Security.Claims;
using System.Text.Encodings.Web;
using AppConfig.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AppConfig.Api.Seguridad;

/// <summary>Dos mundos separados: una sesión no sirve para consumir configuración, ni una API key para gestionarla.</summary>
public static class Esquemas
{
    public const string Sesion = "Sesion";
    public const string ApiKey = "ApiKey";

    /// <summary>Políticas: el mismo esquema de API key con otro alcance.</summary>
    public const string ApiKeyEscritura = "ApiKeyEscritura",
        ApiKeyFlags = "ApiKeyFlags";
    public const string ClaimAlcance = "alcance";
    public const string Cookie = "appconfig";
    public const string ClaimEntorno = "entorno";

    public static Guid Id(this ClaimsPrincipal usuario) => Guid.Parse(usuario.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static Guid Entorno(this ClaimsPrincipal usuario) => Guid.Parse(usuario.FindFirstValue(ClaimEntorno)!);

    internal static AuthenticateResult Aceptar(string esquema, params Claim[] claims) =>
        AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, esquema)), esquema));
}

public class SesionHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> opciones,
    ILoggerFactory log,
    UrlEncoder codificador,
    Sesiones sesiones
) : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, log, codificador)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Cookies[Esquemas.Cookie] is not { Length: > 0 } valor)
            return AuthenticateResult.NoResult();
        return await sesiones.ValidarAsync(valor, Context.RequestAborted) is { } usuario
            ? Esquemas.Aceptar(Scheme.Name, new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()))
            : AuthenticateResult.Fail("Sesión caducada.");
    }
}

/// <summary>Cabecera <c>X-Api-Key</c> o <c>Authorization: Bearer</c>. Nunca en la URL, que acaba en los logs.</summary>
public class ApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> opciones,
    ILoggerFactory log,
    UrlEncoder codificador,
    ConsumirConfiguracion casos
) : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, log, codificador)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var valor = Request.Headers["X-Api-Key"].ToString();
        var autorizacion = Request.Headers.Authorization.ToString();
        if (valor.Length == 0 && autorizacion.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            valor = autorizacion[7..].Trim();
        if (valor.Length == 0)
            return AuthenticateResult.NoResult();
        return await casos.AutenticarAsync(valor, Context.RequestAborted) is { } key
            ? Esquemas.Aceptar(
                Scheme.Name,
                new Claim(ClaimTypes.NameIdentifier, key.Id.ToString()),
                new Claim(Esquemas.ClaimEntorno, key.EntornoId.ToString()),
                new Claim(Esquemas.ClaimAlcance, key.Alcance.ToString()),
                new Claim(ClaimTypes.Expiration, key.Expira?.ToString("O") ?? "")
            )
            : AuthenticateResult.Fail("API key no válida.");
    }
}
