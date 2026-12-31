using System.Net;
using AppConfig.Sdk;
using Microsoft.Extensions.Configuration;
using static AppConfig.Api.Tests.ApiFactory;

namespace AppConfig.Api.Tests;

/// <summary>SDK: copia local y publicación.</summary>
[Collection(Coleccion.Nombre)]
public class ClienteTests(ApiFactory api)
{
    internal static ConfigurationRoot Construir(HttpMessageHandler handler, string key, Action<AppConfigOpciones>? mas = null) =>
        (ConfigurationRoot)
            new ConfigurationBuilder()
                .AddAppConfig(o =>
                {
                    (o.Url, o.ApiKey, o.Handler) = ("http://localhost", key, handler);
                    mas?.Invoke(o);
                })
                .Build();

    private sealed class Caido(HttpStatusCode? estado) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage peticion, CancellationToken ct) =>
            estado is { } e
                ? Task.FromResult(new HttpResponseMessage(e) { Content = new StringContent("") })
                : throw new HttpRequestException("Sin conexión");
    }

    [Fact]
    public async Task Con_copia_local_se_arranca_aunque_AppConfig_no_responda()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (
            await admin.PublicarAsync(ruta + "prod", 0, ("Db:Password", "Secreto", "muy-secreto"), ("beta", "Flag", "true"))
        ).JsonAsync();
        var key = await KeyAsync(admin, ruta + "prod");
        var carpeta = Directory.CreateTempSubdirectory("appconfig-");
        var copia = Path.Combine(carpeta.FullName, "sub", "copia");
        try
        {
            using (Construir(api.Server.CreateHandler(), key, o => o.CopiaLocal = copia)) { }
            Assert.DoesNotContain("muy-secreto", File.ReadAllText(copia));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(copia)!));

            foreach (HttpStatusCode? estado in new HttpStatusCode?[] { null, HttpStatusCode.BadGateway })
            {
                var fallos = new List<Exception>();
                using var configuracion = Construir(new Caido(estado), key, o =>
                    (o.CopiaLocal, o.AlFallar) = (copia, ex =>
                    {
                        lock (fallos)
                            fallos.Add(ex);
                    })
                );
                Assert.Equal(("muy-secreto", "true"), (configuracion["Db:Password"], configuracion["FeatureFlags:beta"]));
                lock (fallos)
                    Assert.NotEmpty(fallos);
            }
            // Una key revocada no se puede seguir usando con la copia; ni la copia con otra key; ni una dañada.
            Assert.ThrowsAny<Exception>(() => Construir(new Caido(HttpStatusCode.Unauthorized), key, o => o.CopiaLocal = copia));
            Assert.ThrowsAny<Exception>(() => Construir(new Caido(null), key + "x", o => o.CopiaLocal = copia));
            File.WriteAllBytes(copia, File.ReadAllBytes(copia)[..^1]);
            Assert.ThrowsAny<Exception>(() => Construir(new Caido(null), key, o => o.CopiaLocal = copia));
        }
        finally
        {
            carpeta.Delete(true);
        }
    }

    [Fact]
    public async Task Una_key_de_escritura_publica_lo_suyo_y_no_puede_leer()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "dev", 0, ("Token", "Secreto", "x"))).JsonAsync();
        var key = await KeyAsync(
            admin,
            ruta + "dev",
            new
            {
                nombre = "ci",
                alcance = "Escritura",
                limite = "Web",
            }
        );
        using var cliente = new AppConfigCliente(new Uri("http://localhost"), key, api.Server.CreateHandler());

        Assert.Equal(new ResultadoPublicacion(2, null), await cliente.PublicarAsync([new("Web:Version", "Texto", "1.2.3")], "Despliegue"));
        Assert.Contains(
            "Token",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.PublicarAsync([new("Token", "Secreto", "y")]))).Message
        );
        Assert.Equal(HttpStatusCode.Forbidden, (await Assert.ThrowsAsync<HttpRequestException>(() => cliente.ObtenerAsync())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Aplicacion(key).PostAsync("/ofrep/v1/evaluate/flags", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await api.Aplicacion(await KeyAsync(admin, ruta + "dev")).PostAsync("/api/v1/config", null)).StatusCode
        );

        var config = await api.Aplicacion(await KeyAsync(admin, ruta + "dev")).LeerAsync("/api/v1/config");
        Assert.Equal("""{"Token":"x","Web:Version":"1.2.3"}""", config["valores"]!.ToJsonString());
        Assert.Equal("api:ci", (await admin.LeerAsync(ruta + "dev/versiones"))[0]!["autor"]!.GetValue<string>());
    }
}
