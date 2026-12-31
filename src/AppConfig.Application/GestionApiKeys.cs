using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Una API key da acceso a los secretos del entorno, incluidos los heredados: solo las gestiona un administrador.</summary>
public class GestionApiKeys(
    Acceso acceso,
    IApiKeyRepository keys,
    ILecturaRepository lecturas,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    INotificadorCambios notificador,
    TimeProvider reloj
)
{
    public async Task<IReadOnlyList<ApiKey>> ListarAsync(Guid actor, string proyecto, string entorno, CancellationToken ct = default) =>
        await keys.ListarAsync((await ContextoAsync(actor, proyecto, entorno, ct)).Entorno.Id, ct);

    public async Task<(ApiKey Key, string Valor)> CrearAsync(
        Guid actor,
        string proyecto,
        string entorno,
        string nombre,
        int? dias,
        Alcance alcance = Alcance.Lectura,
        string? limite = null,
        CancellationToken ct = default
    )
    {
        var contexto = await ContextoAsync(actor, proyecto, entorno, ct);
        var emitida = ApiKey.Emitir(contexto.Entorno.Id, nombre, dias, contexto.Usuario.Nombre, reloj.Ahora(), alcance, limite);
        keys.Agregar(emitida.Key);
        auditoria.Agregar(
            new(
                contexto.Usuario.Nombre,
                "apikey.creada",
                contexto.Ambito,
                $"{emitida.Key.Nombre} ({alcance.ToString().ToLowerInvariant()}{(emitida.Key.Limite is { } l ? $" en {l}" : "")})",
                reloj.Ahora()
            )
        );
        await trabajo.GuardarAsync(ct);
        return emitida;
    }

    public async Task RevocarAsync(Guid actor, string proyecto, string entorno, Guid id, CancellationToken ct = default)
    {
        var contexto = await ContextoAsync(actor, proyecto, entorno, ct);
        if (await keys.ObtenerAsync(id, ct) is not { } key || key.EntornoId != contexto.Entorno.Id)
            throw new NoEncontradoException("La API key no existe.");
        key.Revocar(reloj.Ahora());
        auditoria.Agregar(new(contexto.Usuario.Nombre, "apikey.revocada", contexto.Ambito, key.Nombre, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        notificador.Avisar(contexto.Proyecto.Id); // Corta ya las conexiones abiertas con ella.
    }

    public const int LecturasMaximo = 200;

    /// <summary>Qué aplicaciones han recibido la configuración, desde dónde y qué versión.</summary>
    public async Task<IReadOnlyList<Lectura>> LecturasAsync(Guid actor, string proyecto, string entorno, CancellationToken ct = default) =>
        await lecturas.ListarAsync((await ContextoAsync(actor, proyecto, entorno, ct)).Ambito, LecturasMaximo, ct);

    private async Task<Contexto> ContextoAsync(Guid actor, string proyecto, string entorno, CancellationToken ct)
    {
        await acceso.AdministradorAsync(actor, ct);
        return await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
    }
}
