using System.Net;
using System.Net.Http.Json;
using AppConfig.Application;
using AppConfig.Domain;
using AppConfig.MySql.Context;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static AppConfig.Api.Tests.ApiFactory;

namespace AppConfig.Api.Tests;

[Collection(Coleccion.Nombre)]
public class SeguridadTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> EntrarAsync(HttpClient http, string usuario, string password) =>
        http.PostAsJsonAsync("/api/sesion", new { usuario, password });

    private static Task<HttpResponseMessage> CodigoAsync(HttpClient http, string valor) =>
        http.PostAsJsonAsync("/api/sesion/codigo", new { valor });

    private async Task<(HttpClient Http, string Id, string Nombre)> UsuarioAsync(HttpClient admin)
    {
        var (http, id) = await api.UsuarioAsync(admin);
        return (http, id, (await http.LeerAsync("/api/sesion"))["nombre"]!.GetValue<string>());
    }

    private static async Task<string> ActivarAsync(HttpClient http)
    {
        var secreto = (await (await http.PostAsync("/api/cuenta/2fa", null)).JsonAsync())["secreto"]!.GetValue<string>();
        // El código del paso anterior: el actual queda libre para entrar después.
        var activado = await (
            await http.PostAsJsonAsync("/api/cuenta/2fa/activar", new { valor = Totp.Codigo(secreto, DateTime.UtcNow.AddSeconds(-30)) })
        ).JsonAsync();
        Assert.Equal(10, activado["recuperacion"]!.AsArray().Count);
        return secreto;
    }

    [Fact]
    public async Task Quien_falla_desde_fuera_se_bloquea_a_si_mismo_y_no_al_dueno()
    {
        var admin = await api.EntrarAsync();
        var (dueno, _, nombre) = await UsuarioAsync(admin);
        var atacante = api.Anonimo();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(atacante, nombre, "no-es-la-clave")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(atacante, nombre, Password)).StatusCode); // Aunque ahora acierte.
        Assert.Equal(HttpStatusCode.OK, (await EntrarAsync(dueno, nombre, Password)).StatusCode); // Su navegador ya era conocido.

        var auditoria = (await admin.LeerAsync("/api/auditoria"))
            .AsArray()
            .Where(r => r!["autor"]!.GetValue<string>() == nombre)
            .Select(r => r!["accion"]!.GetValue<string>())
            .ToList();
        Assert.Equal(6, auditoria.Count(a => a == "acceso.fallido"));
        Assert.Single(auditoria, "acceso.bloqueado");
    }

    [Fact]
    public async Task Un_navegador_conocido_tambien_se_bloquea_si_falla_mucho()
    {
        var (dueno, _, nombre) = await UsuarioAsync(await api.EntrarAsync());
        for (var i = 0; i < 5; i++)
            await EntrarAsync(dueno, nombre, "no-es-la-clave");
        Assert.Equal(HttpStatusCode.Unauthorized, (await EntrarAsync(dueno, nombre, Password)).StatusCode);
    }

    [Fact]
    public async Task El_intento_con_una_cuenta_que_no_existe_no_guarda_lo_escrito()
    {
        var admin = await api.EntrarAsync();
        await EntrarAsync(api.Anonimo(), "escribi-aqui-mi-clave", "x");
        Assert.DoesNotContain("escribi-aqui", (await admin.LeerAsync("/api/auditoria")).ToJsonString());
    }

    [Fact]
    public async Task Con_segundo_factor_la_contrasena_no_basta()
    {
        var (http, _, nombre) = await UsuarioAsync(await api.EntrarAsync());
        var secreto = await ActivarAsync(http);
        var otro = api.Anonimo();
        Assert.True((await (await EntrarAsync(otro, nombre, Password)).JsonAsync())["codigoPendiente"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Unauthorized, (await otro.GetAsync("/api/proyectos")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CodigoAsync(otro, "000000x")).StatusCode);

        var codigo = Totp.Codigo(secreto, DateTime.UtcNow);
        (await CodigoAsync(otro, codigo)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await otro.GetAsync("/api/proyectos")).StatusCode);

        var repetido = api.Anonimo();
        await EntrarAsync(repetido, nombre, Password);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CodigoAsync(repetido, codigo)).StatusCode);
    }

    [Fact]
    public async Task El_valor_pendiente_no_sirve_como_sesion()
    {
        var (http, _, nombre) = await UsuarioAsync(await api.EntrarAsync());
        await ActivarAsync(http);
        var crudo = api.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        crudo.DefaultRequestHeaders.Add("X-Requested-With", "tests");
        var cookie = (await EntrarAsync(crudo, nombre, Password)).Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("appconfig-2fa=", cookie);
        crudo.DefaultRequestHeaders.Add("Cookie", "appconfig=" + cookie.Split('=', 2)[1].Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await crudo.GetAsync("/api/proyectos")).StatusCode);
    }

    [Fact]
    public async Task Los_codigos_se_bloquean_y_un_administrador_puede_restablecer_el_segundo_factor()
    {
        var admin = await api.EntrarAsync();
        var (http, id, nombre) = await UsuarioAsync(admin);
        var secreto = await ActivarAsync(http);
        var otro = api.Anonimo();
        await EntrarAsync(otro, nombre, Password);
        for (var i = 0; i < 5; i++)
            await CodigoAsync(otro, "x");
        Assert.Equal(HttpStatusCode.Unauthorized, (await CodigoAsync(otro, Totp.Codigo(secreto, DateTime.UtcNow))).StatusCode);

        (await admin.DeleteAsync($"/api/usuarios/{id}/2fa")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/sesion")).StatusCode);
        Assert.Null((await (await EntrarAsync(api.Anonimo(), nombre, Password)).JsonAsync())["codigoPendiente"]);
    }

    [Fact]
    public async Task Al_quitar_el_segundo_factor_los_fallos_y_el_bloqueo_quedan_en_la_auditoria()
    {
        var admin = await api.EntrarAsync();
        var (http, _, nombre) = await UsuarioAsync(admin);
        var secreto = await ActivarAsync(http);
        Task<HttpResponseMessage> QuitarAsync(string valor) => http.PostAsJsonAsync("/api/cuenta/2fa/quitar", new { valor });
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await QuitarAsync("x")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await QuitarAsync(Totp.Codigo(secreto, DateTime.UtcNow))).StatusCode); // Aunque ahora acierte.

        var auditoria = (await admin.LeerAsync("/api/auditoria"))
            .AsArray()
            .Where(r => r!["autor"]!.GetValue<string>() == nombre)
            .Select(r => r!["accion"]!.GetValue<string>())
            .ToList();
        Assert.Equal(6, auditoria.Count(a => a == "acceso.fallido"));
        Assert.Single(auditoria, "acceso.bloqueado");
        Assert.DoesNotContain("2fa.quitado", auditoria);
    }

    [Fact]
    public async Task Las_lecturas_de_las_aplicaciones_quedan_registradas()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "prod", 0, ("Token", "Secreto", "x"))).JsonAsync();
        var app = api.Aplicacion(await KeyAsync(admin, ruta + "prod"));
        await app.LeerAsync("/api/v1/config");
        await app.LeerAsync("/api/v1/config");
        await (await admin.PublicarAsync(ruta + "prod", 1, ("A", "Texto", "1"))).JsonAsync();
        await app.LeerAsync("/api/v1/config");

        var lecturas = (await admin.LeerAsync(ruta + "prod/lecturas")).AsArray();
        Assert.Equal([(2, 1), (1, 2)], lecturas.Select(l => (l!["version"]!.GetValue<int>(), l["veces"]!.GetValue<int>())));
        Assert.All(lecturas, l => Assert.Equal("tests", l!["nombre"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Recifrar_permite_retirar_la_clave_maestra_antigua()
    {
        var (vieja, nueva) = (Convert.ToBase64String(new byte[32]), Convert.ToBase64String(Enumerable.Repeat((byte)7, 32).ToArray()));
        var original = api.Otro([]);
        var admin = await original.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "prod", 0, ("Token", "Secreto", "uno"), ("A", "Texto", "1"))).JsonAsync();
        await (await admin.PublicarAsync(ruta + "prod", 1, ("A", "Texto", "2"))).JsonAsync();
        var key = await KeyAsync(admin, ruta + "prod");
        var secreto = await ActivarAsync(admin);

        await using (
            var ambito = original
                .Otro(new() { ["AppConfig:ClaveMaestra"] = nueva, ["AppConfig:ClavesAnteriores:0"] = vieja }, mismaBase: true)
                .Services.CreateAsyncScope()
        )
        {
            var caso = ambito.ServiceProvider.GetRequiredService<RecifrarSecretos>();
            Assert.Equal(4, await caso.EjecutarAsync()); // Lo vigente, dos versiones y el segundo factor.
            Assert.Equal(0, await caso.EjecutarAsync());
        }

        var sinVieja = original.Otro(new() { ["AppConfig:ClaveMaestra"] = nueva }, mismaBase: true);
        Assert.Equal("uno", (await sinVieja.Aplicacion(key).LeerAsync("/api/v1/config"))["valores"]!["Token"]!.GetValue<string>());
        var http = sinVieja.Anonimo();
        await EntrarAsync(http, "admin", AdminPassword);
        (await CodigoAsync(http, Totp.Codigo(secreto, DateTime.UtcNow))).EnsureSuccessStatusCode();
        // El secreto no aparece como modificado en el historial.
        Assert.Equal("A", (await http.LeerAsync(ruta + "prod/versiones/2"))["cambios"]!.AsArray().Single()!["clave"]!.GetValue<string>());
        await (await http.PostAsJsonAsync(ruta + "prod/versiones/1/revertir", new { versionEsperada = 2 })).JsonAsync();
        await using var final = original.Services.CreateAsyncScope();
        await final.ServiceProvider.GetRequiredService<AppConfigDbContext>().Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task Avisa_de_las_api_keys_que_van_a_caducar()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var corta = (await (await admin.PostAsJsonAsync(ruta + "dev/keys", new { nombre = "corta", dias = 10 })).JsonAsync())[
            "valor"
        ]!.GetValue<string>();
        await (await admin.PostAsJsonAsync(ruta + "dev/keys", new { nombre = "larga", dias = 90 })).JsonAsync();
        var avisos = (await admin.LeerAsync("/api/avisos"))["keys"]!
            .AsArray()
            .Where(k => k!["proyecto"]!.GetValue<string>() == ruta.Split('/')[3]);
        Assert.Equal("corta", Assert.Single(avisos)!["nombre"]!.GetValue<string>());

        var caduca = new TaskCompletionSource<DateTimeOffset>();
        using var configuracion = (IDisposable)
            ClienteTests.Construir(api.Server.CreateHandler(), corta, o => o.AlCaducarPronto = f => caduca.TrySetResult(f));
        Assert.InRange(
            await caduca.Task.WaitAsync(TimeSpan.FromSeconds(5)),
            DateTimeOffset.UtcNow.AddDays(9),
            DateTimeOffset.UtcNow.AddDays(10)
        );
    }
}
