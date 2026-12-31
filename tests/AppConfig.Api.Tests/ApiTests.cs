using System.Net;
using System.Net.Http.Json;
using AppConfig.MySql.Context;
using AppConfig.Sdk;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using static AppConfig.Api.Tests.ApiFactory;

namespace AppConfig.Api.Tests;

[Collection(Coleccion.Nombre)]
public class ApiTests(ApiFactory api)
{
    [Fact]
    public async Task Una_aplicacion_recibe_su_configuracion_resuelta_con_tipos_y_secretos()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (
            await admin.PublicarAsync(
                ruta + "base",
                0,
                ("Smtp:Host", "Texto", "localhost"),
                ("Reintentos", "Numero", "3"),
                ("Db:Password", "Secreto", "secreto-base"),
                ("nuevo-pago", "Flag", "false")
            )
        ).JsonAsync();
        await (
            await admin.PublicarAsync(
                ruta + "prod",
                0,
                ("Smtp:Host", "Texto", "smtp.example.com"),
                ("nuevo-pago", "Flag", "true"),
                ("Cors", "Json", "[\"a\",\"b\"]")
            )
        ).JsonAsync();

        var config = await api.Aplicacion(await KeyAsync(admin, ruta + "prod")).LeerAsync("/api/v1/config");

        Assert.Equal("prod", config["entorno"]!.GetValue<string>());
        Assert.Equal(
            """{"Cors":["a","b"],"Db:Password":"secreto-base","Reintentos":3,"Smtp:Host":"smtp.example.com"}""",
            config["valores"]!.ToJsonString()
        );
        Assert.Equal("""{"nuevo-pago":true}""", config["flags"]!.ToJsonString());
    }

    [Fact]
    public async Task El_etag_evita_descargas_y_cambia_tambien_al_cambiar_la_base()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var app = api.Aplicacion(await KeyAsync(admin, ruta + "dev"));
        var etag = (await app.GetAsync("/api/v1/config")).Headers.ETag!;

        Assert.Equal(HttpStatusCode.NotModified, (await PedirAsync()).StatusCode);
        await (await admin.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1"))).JsonAsync();
        Assert.Equal(HttpStatusCode.NotModified, (await PedirAsync()).StatusCode); // Otro entorno no le afecta.
        await (await admin.PublicarAsync(ruta + "base", 0, ("A", "Texto", "1"))).JsonAsync();
        var nueva = await PedirAsync();
        Assert.Equal(HttpStatusCode.OK, nueva.StatusCode);
        Assert.NotEqual(etag, nueva.Headers.ETag);

        Task<HttpResponseMessage> PedirAsync()
        {
            var peticion = new HttpRequestMessage(HttpMethod.Get, "/api/v1/config");
            peticion.Headers.IfNoneMatch.Add(etag);
            return app.SendAsync(peticion);
        }
    }

    [Fact]
    public async Task Los_secretos_se_guardan_cifrados_y_solo_se_ven_al_revelarlos()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "dev", 0, ("Token", "Secreto", "valor-muy-secreto"))).JsonAsync();
        await (await admin.PublicarAsync(ruta + "dev", 1, ("Token", "Secreto", "otro-muy-secreto"))).JsonAsync();

        Assert.DoesNotContain("muy-secreto", (await admin.LeerAsync(ruta + "dev/config")).ToJsonString());
        Assert.DoesNotContain("muy-secreto", (await admin.LeerAsync(ruta + "dev/versiones/2")).ToJsonString());
        await using (var ambito = api.Services.CreateAsyncScope())
        {
            var bd = ambito.ServiceProvider.GetRequiredService<AppConfigDbContext>().Database;
            foreach (
                var guardado in await bd.SqlQueryRaw<string>(
                        "SELECT Entradas AS Value FROM versiones UNION ALL SELECT Entradas FROM configuraciones"
                    )
                    .ToListAsync()
            )
                Assert.DoesNotContain("muy-secreto", guardado);
        }

        var revelado = await (await admin.PostAsJsonAsync(ruta + "dev/secretos/revelar", new { clave = "Token" })).JsonAsync();
        Assert.Equal("otro-muy-secreto", revelado["valor"]!.GetValue<string>());
        Assert.Contains((await admin.LeerAsync("/api/auditoria")).AsArray(), r =>
            r!["accion"]!.GetValue<string>() == "secreto.revelado" && r["ambito"]!.GetValue<string>() == $"{ruta.Split('/')[3]}/dev"
        );
    }

    [Fact]
    public async Task Revertir_recupera_tambien_los_secretos_y_deja_constancia()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "prod", 0, ("Token", "Secreto", "bueno"), ("A", "Texto", "1"))).JsonAsync();
        await (await admin.PublicarAsync(ruta + "prod", 1, ("Token", "Secreto", "roto"), ("A", "Texto", null))).JsonAsync();
        var revertida = await (await admin.PostAsJsonAsync(ruta + "prod/versiones/1/revertir", new { versionEsperada = 2 })).JsonAsync();

        Assert.Equal(3, revertida["version"]!.GetValue<int>());
        var config = await api.Aplicacion(await KeyAsync(admin, ruta + "prod")).LeerAsync("/api/v1/config");
        Assert.Equal("""{"A":"1","Token":"bueno"}""", config["valores"]!.ToJsonString());
        var historial = (await admin.LeerAsync(ruta + "prod/versiones")).AsArray();
        Assert.Equal([3, 2, 1], historial.Select(v => v!["numero"]!.GetValue<int>()));
        Assert.All(historial, v => Assert.Equal("admin", v!["autor"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Si_dos_personas_publican_a_la_vez_solo_gana_una()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var estados = (await Task.WhenAll(Enumerable.Range(0, 8).Select(i => admin.PublicarAsync(ruta + "dev", 0, ("A", "Texto", $"{i}")))))
            .Select(r => r.StatusCode)
            .ToList();
        Assert.Single(estados, HttpStatusCode.OK);
        Assert.Equal(7, estados.Count(e => e == HttpStatusCode.Conflict));
        Assert.Single((await admin.LeerAsync(ruta + "dev/versiones")).AsArray());
    }

    [Fact]
    public async Task Un_junior_edita_dev_pero_ni_prod_ni_base()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "base", 0, ("Token", "Secreto", "de-la-base"))).JsonAsync();
        var (junior, id) = await api.UsuarioAsync(admin);
        Assert.Empty((await junior.LeerAsync("/api/proyectos")).AsArray());
        (await ConcederAsync(admin, id, ruta, "dev", "Editor")).EnsureSuccessStatusCode();
        (await ConcederAsync(admin, id, ruta, "prod", "Lector")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await junior.PublicarAsync(ruta + "dev", 0, ("A", "Texto", "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await junior.GetAsync(ruta + "prod/config")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await junior.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await junior.PublicarAsync(ruta + "base", 1, ("A", "Texto", "1"))).StatusCode);
        // No puede saltarse la base pidiendo el secreto heredado, ni crear una API key que lo lea.
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await junior.PostAsJsonAsync(ruta + "dev/secretos/revelar", new { clave = "Token" })).StatusCode
        );
        Assert.Equal(HttpStatusCode.Forbidden, (await junior.PostAsJsonAsync(ruta + "dev/keys", new { nombre = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await junior.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await junior.GetAsync("/api/auditoria")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await junior.PostAsJsonAsync("/api/proyectos", new { clave = "x", nombre = "x" })).StatusCode
        );

        (await ConcederAsync(admin, id, ruta, "dev", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await junior.GetAsync(ruta + "dev/config")).StatusCode);
    }

    [Fact]
    public async Task Sesiones_y_api_keys_no_son_intercambiables()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var app = api.Aplicacion(await KeyAsync(admin, ruta + "dev"));
        app.DefaultRequestHeaders.Add("X-Requested-With", "tests");
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/v1/config")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetAsync(ruta + "dev/config")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.PublicarAsync(ruta + "dev", 0, ("A", "Texto", "1"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Aplicacion("appcfg_inventada").GetAsync("/api/v1/config")).StatusCode);
    }

    [Fact]
    public async Task Una_key_revocada_deja_de_valer_y_corta_su_conexion()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var key = await KeyAsync(admin, ruta + "dev");
        using var cliente = new AppConfigCliente(new Uri("http://localhost"), key, api.Server.CreateHandler());
        await using var eventos = cliente.EscucharAsync().GetAsyncEnumerator();
        Assert.True(await eventos.MoveNextAsync());

        var id = (await admin.LeerAsync(ruta + "dev/keys"))[0]!["id"]!.GetValue<string>();
        (await admin.DeleteAsync($"{ruta}dev/keys/{id}")).EnsureSuccessStatusCode();

        Assert.False(await eventos.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.Aplicacion(key).GetAsync("/api/v1/config")).StatusCode);
    }

    [Fact]
    public async Task El_sdk_aplica_los_cambios_sin_reiniciar()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (
            await admin.PublicarAsync(
                ruta + "prod",
                0,
                ("Smtp", "Json", """{"Host":"uno","Puertos":[25,587]}"""),
                ("beta", "Flag", "false")
            )
        ).JsonAsync();
        var key = await KeyAsync(admin, ruta + "prod");
        using var configuracion = (ConfigurationRoot)
            new ConfigurationBuilder()
                .AddAppConfig(o => (o.Url, o.ApiKey, o.Handler) = ("http://localhost", key, api.Server.CreateHandler()))
                .Build();
        Assert.Equal(
            ("uno", "587", "false"),
            (configuracion["Smtp:Host"], configuracion["Smtp:Puertos:1"], configuracion["FeatureFlags:beta"])
        );

        var recargada = new TaskCompletionSource();
        ChangeToken.OnChange(configuracion.GetReloadToken, () =>
        {
            if (configuracion["FeatureFlags:beta"] == "true")
                recargada.TrySetResult();
        });
        await (await admin.PublicarAsync(ruta + "prod", 1, ("beta", "Flag", "true"))).JsonAsync();
        await recargada.Task.WaitAsync(TimeSpan.FromSeconds(10)); // Menos que el latido y el sondeo: ha tenido que llegar por el aviso.
    }

    [Fact]
    public async Task Rechaza_cambiar_el_tipo_de_una_clave_que_otro_entorno_sobrescribe()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "dev", 0, ("Token", "Texto", "plano"))).JsonAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PublicarAsync(ruta + "base", 0, ("Token", "Secreto", "x"))).StatusCode);
        Assert.Equal(0, (await admin.LeerAsync(ruta + "base/config"))["version"]!.GetValue<int>());
    }

    [Fact]
    public async Task Peticiones_mal_formadas_o_de_otro_sitio_se_rechazan()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync(ruta + "dev/versiones", new { versionEsperada = 0 })).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync(ruta + "dev/versiones", new { versionEsperada = 0, cambios = new object?[] { null } })).StatusCode
        );
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PublicarAsync(ruta + "dev", 0, ("A", "Inventado", "1"))).StatusCode);
        admin.DefaultRequestHeaders.Remove("X-Requested-With");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PublicarAsync(ruta + "dev", 0, ("A", "Texto", "1"))).StatusCode);
    }

    [Fact]
    public async Task Cambiar_la_password_o_desactivar_la_cuenta_cierra_las_sesiones()
    {
        var admin = await api.EntrarAsync();
        var (usuario, id) = await api.UsuarioAsync(admin);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await usuario.PostAsJsonAsync("/api/sesion/password", new { actual = "no-es-esta-clave", nueva = "otra-clave-de-prueba" })
            ).StatusCode
        );
        (
            await usuario.PostAsJsonAsync("/api/sesion/password", new { actual = Password, nueva = "otra-clave-de-prueba" })
        ).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await usuario.GetAsync("/api/sesion")).StatusCode);

        var nombre = (await admin.LeerAsync("/api/usuarios")).AsArray().Single(u => u!["id"]!.GetValue<string>() == id)![
            "nombre"
        ]!.GetValue<string>();
        var otra = await api.EntrarAsync(nombre, "otra-clave-de-prueba");
        (await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { esAdmin = false, activo = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await otra.GetAsync("/api/sesion")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await api.Anonimo().PostAsJsonAsync("/api/sesion", new { usuario = nombre, password = "otra-clave-de-prueba" })).StatusCode
        );
    }

    [Fact]
    public async Task Borrar_un_proyecto_exige_confirmarlo_y_conserva_la_auditoria()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var clave = ruta.Split('/')[3];
        await (await admin.PublicarAsync(ruta + "dev", 0, ("A", "Texto", "1"))).JsonAsync();
        var (_, id) = await api.UsuarioAsync(admin);
        (await ConcederAsync(admin, id, ruta, "dev", "Lector")).EnsureSuccessStatusCode();
        var app = api.Aplicacion(await KeyAsync(admin, ruta + "dev"));

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync("/api/proyectos/" + clave)).StatusCode);
        (await admin.DeleteAsync($"/api/proyectos/{clave}?confirmar={clave}")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetAsync("/api/v1/config")).StatusCode);
        Assert.Contains((await admin.LeerAsync("/api/auditoria")).AsArray(), r =>
            r!["accion"]!.GetValue<string>() == "proyecto.borrado" && r["ambito"]!.GetValue<string>() == clave
        );
    }

    [Fact]
    public async Task El_panel_y_el_estado_responden()
    {
        // El panel lo genera «npm run build»: aquí basta con saber que se sirve lo que haya en wwwroot.
        var web = Directory.CreateTempSubdirectory("appconfig-web-").FullName;
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "<title>AppConfig</title>");
        await using var servidor = api.Otro(new() { ["webroot"] = web }, mismaBase: true);
        using var http = servidor.CreateClient();
        Assert.Contains("<title>AppConfig</title>", await http.GetStringAsync("/"));
        Assert.Equal("Healthy", await http.GetStringAsync("/health"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/proyectos")).StatusCode);
    }
}
