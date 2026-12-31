using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AppConfig.Application;

public static class ServiceExtensions
{
    /// <summary>Registra los casos de uso. Quien llama aporta los adaptadores de los puertos.</summary>
    public static IServiceCollection AddAppConfigApplication(this IServiceCollection servicios)
    {
        servicios.TryAddSingleton(TimeProvider.System);
        return servicios
            .AddScoped<Acceso>()
            .AddScoped<Sesiones>()
            .AddScoped<GestionProyectos>()
            .AddScoped<GestionConfiguracion>()
            .AddScoped<GestionApiKeys>()
            .AddScoped<GestionUsuarios>()
            .AddScoped<ConsultarAuditoria>()
            .AddScoped<ConsumirConfiguracion>()
            .AddScoped<Publicador>()
            .AddScoped<GestionPropuestas>()
            .AddScoped<GestionReglas>()
            .AddScoped<CompararEntornos>()
            .AddScoped<SegundoFactor>()
            .AddScoped<VinculoSso>()
            .AddScoped<CambiosDePlantilla>()
            .AddScoped<Avisos>()
            .AddScoped<RecifrarSecretos>();
    }

    internal static DateTime Ahora(this TimeProvider reloj) => reloj.GetUtcNow().UtcDateTime;
}
