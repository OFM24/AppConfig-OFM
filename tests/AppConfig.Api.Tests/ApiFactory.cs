using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AppConfig.MySql.Context;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Testcontainers.MySql;

namespace AppConfig.Api.Tests;

[CollectionDefinition(Nombre)]
public class Coleccion : ICollectionFixture<ApiFactory>
{
    public const string Nombre = "api";
}

/// <summary>
/// API completa con una base de datos vacía. Usa el servidor de APPCONFIG_TEST_MYSQL (cadena sin base de datos)
/// o, si no está definida, un contenedor de Docker.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminPassword = "clave-de-prueba-inicial";
    public const string Password = "clave-de-prueba-larga";
    private MySqlContainer? _contenedor;
    private string _cadena = "",
        _servidor = "";
    private Dictionary<string, string> _ajustes = [];

    public async Task InitializeAsync()
    {
        var servidor = Environment.GetEnvironmentVariable("APPCONFIG_TEST_MYSQL");
        if (string.IsNullOrEmpty(servidor))
        {
            _contenedor = new MySqlBuilder("mysql:8.4").WithUsername("root").Build();
            await _contenedor.StartAsync();
            servidor = _contenedor.GetConnectionString();
        }
        Usar(servidor);
    }

    private void Usar(string servidor)
    {
        _servidor = servidor;
        _cadena = new MySqlConnectionStringBuilder(servidor)
        {
            Database = "appconfig_test_" + Guid.NewGuid().ToString("N"),
        }.ConnectionString;
    }

    /// <summary>Otro servidor de AppConfig con ajustes distintos.</summary>
    /// <param name="mismaBase">False: con su propia base de datos, vacía.</param>
    public ApiFactory Otro(Dictionary<string, string> ajustes, bool mismaBase = false)
    {
        var otro = new ApiFactory { _ajustes = ajustes };
        otro.Usar(_servidor);
        if (mismaBase)
            otro._cadena = _cadena;
        return otro;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        foreach (
            var (clave, valor) in new Dictionary<string, string>
            {
                ["ConnectionStrings:AppConfig"] = _cadena,
                ["AppConfig:ClaveMaestra"] = Convert.ToBase64String(new byte[32]),
                ["AppConfig:LoginsPorMinuto"] = "100000",
                ["APPCONFIG_ADMIN_USER"] = "admin",
                ["APPCONFIG_ADMIN_PASSWORD"] = AdminPassword,
            }.Concat(_ajustes)
        )
            builder.UseSetting(clave, valor);
    }

    /// <summary>Conexión directa a su base de datos, para provocar bloqueos y fallos.</summary>
    public async Task<MySqlConnection> ConexionAsync()
    {
        _ = Services; // Arranca el servidor, que es quien crea las tablas.
        var conexion = new MySqlConnection(_cadena);
        await conexion.OpenAsync();
        return conexion;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await using (var ambito = Services.CreateAsyncScope())
            await ambito.ServiceProvider.GetRequiredService<AppConfigDbContext>().Database.EnsureDeletedAsync();
        await base.DisposeAsync();
        if (_contenedor is not null)
            await _contenedor.DisposeAsync();
    }

    public HttpClient Anonimo()
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add("X-Requested-With", "tests");
        return http;
    }

    public async Task<HttpClient> EntrarAsync(string usuario = "admin", string password = AdminPassword)
    {
        var http = Anonimo();
        (await http.PostAsJsonAsync("/api/sesion", new { usuario, password })).EnsureSuccessStatusCode();
        return http;
    }

    public HttpClient Aplicacion(string key)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add("X-Api-Key", key);
        return http;
    }

    /// <summary>Crea un proyecto y devuelve la ruta de sus entornos.</summary>
    public static async Task<string> ProyectoAsync(HttpClient admin)
    {
        var clave = "p" + Guid.NewGuid().ToString("N")[..12];
        (await admin.PostAsJsonAsync("/api/proyectos", new { clave, nombre = "Proyecto " + clave })).EnsureSuccessStatusCode();
        return $"/api/proyectos/{clave}/entornos/";
    }

    public async Task<(HttpClient Http, string Id)> UsuarioAsync(HttpClient admin)
    {
        var nombre = "u" + Guid.NewGuid().ToString("N")[..12];
        var id = (await (await admin.PostAsJsonAsync("/api/usuarios", new { nombre, password = Password })).JsonAsync())[
            "id"
        ]!.GetValue<string>();
        return (await EntrarAsync(nombre, Password), id);
    }

    public static Task<HttpResponseMessage> ConcederAsync(HttpClient admin, string id, string ruta, string entorno, string? nivel) =>
        admin.PutAsJsonAsync(
            $"/api/usuarios/{id}/permisos",
            new
            {
                proyecto = ruta.Split('/')[3],
                entorno,
                nivel,
            }
        );

    public static async Task<string> KeyAsync(HttpClient admin, string entorno, object? datos = null) =>
        (await (await admin.PostAsJsonAsync(entorno + "/keys", datos ?? new { nombre = "tests" })).JsonAsync())[
            "valor"
        ]!.GetValue<string>();
}

public static class HttpExtensions
{
    public static async Task<JsonNode> JsonAsync(this HttpResponseMessage respuesta)
    {
        var texto = await respuesta.Content.ReadAsStringAsync();
        Assert.True(respuesta.IsSuccessStatusCode, $"{(int)respuesta.StatusCode}: {texto}");
        return JsonNode.Parse(texto)!;
    }

    public static async Task<JsonNode> LeerAsync(this HttpClient http, string ruta) => await (await http.GetAsync(ruta)).JsonAsync();

    public static Task<HttpResponseMessage> PublicarAsync(
        this HttpClient http,
        string entorno,
        int version,
        params (string Clave, string Tipo, string? Valor)[] cambios
    ) =>
        http.PostAsJsonAsync(
            entorno + "/versiones",
            new
            {
                versionEsperada = version,
                cambios = cambios.Select(c => new
                {
                    c.Clave,
                    c.Tipo,
                    c.Valor,
                    quitar = c.Valor is null,
                }),
            },
            JsonSerializerOptions.Web
        );
}
