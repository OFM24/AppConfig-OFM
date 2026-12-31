using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using AppConfig.Domain;
using AppConfig.MySql.Context;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using static AppConfig.Api.Tests.ApiFactory;

namespace AppConfig.Api.Tests;

[Collection(Coleccion.Nombre)]
public class SsoTests(ApiFactory api)
{
    /// <summary>Proveedor OpenID Connect en memoria. Comprueba el secreto y PKCE, y responde con quien se le diga.</summary>
    private sealed class ProveedorFalso : HttpMessageHandler
    {
        private readonly RsaSecurityKey _clave = new(RSA.Create(2048)) { KeyId = "k1" };
        public (string Sub, string Nombre) Persona;
        public string? Nonce,
            Reto;
        public bool Caido;

        /// <summary>Para los ataques: fabrica el token de identidad con esos datos y la clave buena.</summary>
        public Func<SecurityTokenDescriptor, RsaSecurityKey, string>? Falsificar;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken ct)
        {
            if (Caido)
                throw new HttpRequestException("caído");
            var ruta = peticion.RequestUri!.AbsolutePath;
            if (ruta.EndsWith("openid-configuration"))
                return Json(
                    new Dictionary<string, object>
                    {
                        ["issuer"] = "https://sso.test/",
                        ["authorization_endpoint"] = "https://sso.test/connect/authorize",
                        ["token_endpoint"] = "https://sso.test/connect/token",
                        ["jwks_uri"] = "https://sso.test/jwks",
                    }
                );
            if (ruta == "/jwks")
            {
                var p = _clave.Rsa.ExportParameters(false);
                return Json(
                    new
                    {
                        keys = new[]
                        {
                            new
                            {
                                kty = "RSA",
                                kid = "k1",
                                use = "sig",
                                alg = "RS256",
                                n = Base64UrlEncoder.Encode(p.Modulus),
                                e = Base64UrlEncoder.Encode(p.Exponent),
                            },
                        },
                    }
                );
            }
            var datos = HttpUtility.ParseQueryString(await peticion.Content!.ReadAsStringAsync(ct));
            Assert.Equal(("codigo", "secreto-sso"), (datos["code"], datos["client_secret"]));
            Assert.Equal(Reto, Base64UrlEncoder.Encode(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(datos["code_verifier"]!))));
            var datosToken = new SecurityTokenDescriptor
            {
                Issuer = "https://sso.test/",
                Audience = "appconfig",
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new(_clave, SecurityAlgorithms.RsaSha256),
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = Persona.Sub,
                    ["name"] = Persona.Nombre,
                    ["nonce"] = Nonce!,
                },
            };
            return Json(
                new
                {
                    access_token = "x",
                    token_type = "Bearer",
                    id_token = Falsificar?.Invoke(datosToken, _clave) ?? new JsonWebTokenHandler().CreateToken(datosToken),
                }
            );
        }

        private static HttpResponseMessage Json(object o) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json"),
            };
    }

    private (WebApplicationFactory<Program> Servidor, ApiFactory Fabrica, ProveedorFalso Proveedor) Crear(bool crearCuentas = true)
    {
        var proveedor = new ProveedorFalso();
        var fabrica = api.Otro(
            new()
            {
                ["AppConfig:Sso:Autoridad"] = "https://sso.test/",
                ["AppConfig:Sso:ClientId"] = "appconfig",
                ["AppConfig:Sso:ClientSecret"] = "secreto-sso",
                ["AppConfig:Sso:CrearCuentas"] = crearCuentas.ToString(),
            }
        );
        return (fabrica.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.PostConfigure<OpenIdConnectOptions>("Sso", o =>
                    {
                        o.BackchannelHttpHandler = proveedor;
                        o.Backchannel = new HttpClient(proveedor);
                        o.ConfigurationManager =
                            new Microsoft.IdentityModel.Protocols.ConfigurationManager<Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration>(
                                "https://sso.test/.well-known/openid-configuration",
                                new Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfigurationRetriever(),
                                o.Backchannel
                            );
                    }))), fabrica, proveedor);
    }

    private static HttpClient Cliente(WebApplicationFactory<Program> servidor)
    {
        var http = servidor.CreateClient(new() { AllowAutoRedirect = false });
        http.DefaultRequestHeaders.Add("X-Requested-With", "tests");
        return http;
    }

    /// <summary>Va al proveedor y vuelve. Devuelve a dónde acaba el navegador.</summary>
    private static async Task<string> IrAsync(
        HttpClient http,
        ProveedorFalso proveedor,
        string sub,
        string nombre,
        string ruta = "/api/sso/entrar"
    )
    {
        var ida = await http.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.Redirect, ida.StatusCode);
        if (!ida.Headers.Location!.IsAbsoluteUri)
            return ida.Headers.Location.ToString();
        var q = HttpUtility.ParseQueryString(ida.Headers.Location.Query);
        Assert.Equal(
            ("code", "appconfig", "S256", "openid profile"),
            (q["response_type"], q["client_id"], q["code_challenge_method"], q["scope"])
        );
        (proveedor.Persona, proveedor.Nonce, proveedor.Reto) = ((sub, nombre), q["nonce"], q["code_challenge"]);
        var vuelta = await http.GetAsync($"/api/sso/vuelta?code=codigo&state={Uri.EscapeDataString(q["state"]!)}");
        return vuelta.Headers.Location!.ToString();
    }

    private static async Task BorrarAsync(WebApplicationFactory<Program> servidor)
    {
        await using (var ambito = servidor.Services.CreateAsyncScope())
            await ambito.ServiceProvider.GetRequiredService<AppConfigDbContext>().Database.EnsureDeletedAsync();
        await servidor.DisposeAsync();
    }

    [Fact]
    public async Task Entrar_por_el_SSO_crea_una_cuenta_sin_permisos_y_nunca_se_queda_con_otra()
    {
        var (servidor, _, proveedor) = Crear();
        var http = Cliente(servidor);
        Assert.Equal("/", await IrAsync(http, proveedor, "sub-1", "admin")); // Se llama igual que el administrador local.
        var yo = await http.LeerAsync("/api/sesion");
        Assert.Equal(
            ("admin-2", false, true, false),
            (
                yo["nombre"]!.GetValue<string>(),
                yo["esAdmin"]!.GetValue<bool>(),
                yo["sso"]!.GetValue<bool>(),
                yo["conPassword"]!.GetValue<bool>()
            )
        );
        Assert.Empty((await http.LeerAsync("/api/proyectos")).AsArray());

        await IrAsync(Cliente(servidor), proveedor, "sub-1", "admin");
        var admin = Cliente(servidor);
        (await admin.PostAsJsonAsync("/api/sesion", new { usuario = "admin", password = AdminPassword })).EnsureSuccessStatusCode();
        Assert.Equal(2, (await admin.LeerAsync("/api/usuarios")).AsArray().Count); // La segunda vez no crea otra.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await Cliente(servidor).PostAsJsonAsync("/api/sesion", new { usuario = "admin-2", password = "" })).StatusCode
        );
        await BorrarAsync(servidor);
    }

    [Fact]
    public async Task Un_token_de_identidad_sin_la_firma_del_SSO_no_abre_sesion()
    {
        static string Firmar(SecurityTokenDescriptor d, SecurityKey clave, string algoritmo = SecurityAlgorithms.RsaSha256)
        {
            d.SigningCredentials = new(clave, algoritmo);
            return new JsonWebTokenHandler().CreateToken(d);
        }
        var ataques = new Dictionary<string, Func<SecurityTokenDescriptor, RsaSecurityKey, string>>
        {
            ["sin firma"] = (d, k) => $"{Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""")}.{Firmar(d, k).Split('.')[1]}.",
            ["firma vacía"] = (d, k) => Firmar(d, k) is var t ? t[..(t.LastIndexOf('.') + 1)] : "",
            ["HS256 con la clave pública"] = (d, k) =>
                Firmar(d, new SymmetricSecurityKey(k.Rsa.ExportSubjectPublicKeyInfo()) { KeyId = "k1" }, SecurityAlgorithms.HmacSha256),
            ["otra clave con el mismo nombre"] = (d, _) => Firmar(d, new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" }),
        };
        var (servidor, _, proveedor) = Crear();
        var abiertas = new List<string>();
        foreach (var (nombre, falsificar) in ataques)
        {
            proveedor.Falsificar = falsificar;
            var http = Cliente(servidor);
            if (
                await IrAsync(http, proveedor, "sub-falso", "Falso") != "/#/acceso/sso-error"
                || (await http.GetAsync("/api/sesion")).StatusCode != HttpStatusCode.Unauthorized
            )
                abiertas.Add(nombre);
        }
        await BorrarAsync(servidor);
        Assert.Empty(abiertas);
    }

    [Fact]
    public async Task Se_vincula_desde_la_propia_cuenta_y_respeta_el_segundo_factor()
    {
        var (servidor, _, proveedor) = Crear(crearCuentas: false);
        Assert.Equal("/#/acceso/sso-sin-cuenta", await IrAsync(Cliente(servidor), proveedor, "sub-jefa", "Jefa"));

        var admin = Cliente(servidor);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/sso/vincular")).StatusCode);
        (await admin.PostAsJsonAsync("/api/sesion", new { usuario = "admin", password = AdminPassword })).EnsureSuccessStatusCode();
        Assert.Equal("/#/cuenta", await IrAsync(admin, proveedor, "sub-jefa", "Jefa", "/api/sso/vincular"));
        var secreto = (await (await admin.PostAsync("/api/cuenta/2fa", null)).JsonAsync())["secreto"]!.GetValue<string>();
        await (
            await admin.PostAsJsonAsync("/api/cuenta/2fa/activar", new { valor = Totp.Codigo(secreto, DateTime.UtcNow.AddSeconds(-30)) })
        ).JsonAsync();

        var http = Cliente(servidor);
        Assert.Equal("/#/acceso/codigo", await IrAsync(http, proveedor, "sub-jefa", "Jefa"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/sesion")).StatusCode);
        (await http.PostAsJsonAsync("/api/sesion/codigo", new { valor = Totp.Codigo(secreto, DateTime.UtcNow) })).EnsureSuccessStatusCode();
        Assert.Equal("admin", (await http.LeerAsync("/api/sesion"))["nombre"]!.GetValue<string>());
        await BorrarAsync(servidor);
    }

    [Fact]
    public async Task Si_el_SSO_falla_o_la_vuelta_no_es_suya_se_puede_entrar_con_la_cuenta_local()
    {
        var (servidor, _, proveedor) = Crear();
        proveedor.Caido = true;
        var http = Cliente(servidor);
        Assert.Equal("/#/acceso/sso-error", await IrAsync(http, proveedor, "x", "x"));
        Assert.Equal(
            "/#/acceso/sso-error",
            (await http.GetAsync("/api/sso/vuelta?code=robado&state=inventado")).Headers.Location!.ToString()
        );
        Assert.True((await http.LeerAsync("/api/opciones"))["sso"]!.GetValue<bool>());
        (await http.PostAsJsonAsync("/api/sesion", new { usuario = "admin", password = AdminPassword })).EnsureSuccessStatusCode();
        await BorrarAsync(servidor);
    }
}
