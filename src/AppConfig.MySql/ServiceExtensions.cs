using AppConfig.Domain.Puertos;
using AppConfig.MySql.Context;
using AppConfig.MySql.Migrations;
using AppConfig.MySql.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MySqlConnector;

namespace AppConfig.MySql;

public static class ServiceExtensions
{
    public const string ConnectionName = "AppConfig";

    /// <summary>Adaptadores de persistencia. Lee <c>ConnectionStrings:AppConfig</c> y, opcionalmente, <c>AppConfig:MySqlVersion</c>.</summary>
    public static IServiceCollection AddAppConfigMySql(this IServiceCollection servicios, IConfiguration cfg)
    {
        var cadena = cfg.GetConnectionString(ConnectionName);
        if (string.IsNullOrWhiteSpace(cadena))
            throw new InvalidOperationException($"Falta la cadena de conexión 'ConnectionStrings:{ConnectionName}'.");

        // Versión fija en lugar de AutoDetect: así el arranque no depende de que la BD responda.
        var version = new MySqlServerVersion(cfg["AppConfig:MySqlVersion"] ?? "8.4.0");
        servicios.AddDbContext<AppConfigDbContext>(o => o.UseMySql(cadena, version, m => m.EnableRetryOnFailure()));
        servicios.AddScoped<IUnidadTrabajo>(s => s.GetRequiredService<AppConfigDbContext>());
        servicios
            .AddScoped<IProyectoRepository, ProyectoRepository>()
            .AddScoped<IConfiguracionRepository, ConfiguracionRepository>()
            .AddScoped<IUsuarioRepository, UsuarioRepository>()
            .AddScoped<IApiKeyRepository, ApiKeyRepository>()
            .AddScoped<ISesionRepository, SesionRepository>()
            .AddScoped<IAuditoriaRepository, AuditoriaRepository>()
            .AddScoped<IReglasRepository, ReglasRepository>()
            .AddScoped<IPropuestaRepository, PropuestaRepository>()
            .AddScoped<IAccesoRepository, AccesoRepository>()
            .AddScoped<ILecturaRepository, LecturaRepository>();
        servicios.AddSingleton(new DataBaseInitializer(cadena));

        // El driver no atiende a la cancelación mientras negocia la conexión: el límite va en la cadena.
        var cadenaSalud = new MySqlConnectionStringBuilder(cadena)
        {
            ConnectionTimeout = 3,
            DefaultCommandTimeout = 3,
            MaximumPoolSize = 2,
        }.ConnectionString;
        servicios.AddHealthChecks().AddAsyncCheck("mysql", ct => ComprobarAsync(cadenaSalud, ct));
        return servicios;
    }

    // Sin los reintentos del contexto, que con la BD caída tardan más de un minuto.
    private static async Task<HealthCheckResult> ComprobarAsync(string cadena, CancellationToken ct)
    {
        try
        {
            await using var conexion = new MySqlConnection(cadena);
            await conexion.OpenAsync(ct);
            await using var orden = new MySqlCommand("SELECT 1", conexion);
            await orden.ExecuteScalarAsync(ct);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is MySqlException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("MySQL no responde.", ex);
        }
    }
}
