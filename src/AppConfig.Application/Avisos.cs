using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public sealed record AvisoKey(string Proyecto, string Entorno, string Nombre, DateTime Expira, DateTime? UltimoUso);

public sealed record AvisoPropuestas(string Proyecto, string Entorno, int Pendientes);

public sealed record AvisosVisibles(IReadOnlyList<AvisoKey> Keys, IReadOnlyList<AvisoPropuestas> Propuestas);

/// <summary>Lo que necesita atención: API keys a punto de caducar y propuestas sin revisar.</summary>
public class Avisos(
    Acceso acceso,
    IProyectoRepository proyectos,
    IApiKeyRepository keys,
    IPropuestaRepository propuestas,
    ILecturaRepository lecturas,
    IAccesoRepository accesos,
    ISesionRepository sesiones,
    TimeProvider reloj
)
{
    public const int PropuestasMaximo = 500;
    public static readonly TimeSpan RetencionLecturas = TimeSpan.FromDays(365);

    public async Task<AvisosVisibles> VerAsync(Guid actor, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        var entornos = (await proyectos.ListarAsync(ct)).SelectMany(p => p.Entornos.Select(e => (Proyecto: p.Clave, Entorno: e))).ToList();
        var editables = entornos.Where(x => usuario.NivelEn(x.Entorno.Id) == Nivel.Editor).ToDictionary(x => x.Entorno.Id);
        var pendientes = (await propuestas.ListarAsync(editables.Keys, true, PropuestasMaximo, ct))
            .Where(p => !p.EsDe(usuario.Nombre))
            .GroupBy(p => p.EntornoId)
            .Select(g => new AvisoPropuestas(editables[g.Key].Proyecto, editables[g.Key].Entorno.Nombre, g.Count()))
            .ToList();
        return new(usuario.EsAdmin ? await KeysAsync(ct) : [], pendientes);
    }

    /// <summary>Para el servidor: limpia lo caducado y devuelve las API keys de las que hay que avisar.</summary>
    public async Task<IReadOnlyList<AvisoKey>> RevisionDiariaAsync(CancellationToken ct = default)
    {
        var ahora = reloj.Ahora();
        await lecturas.BorrarAnterioresAsync(ahora - RetencionLecturas, ct);
        await accesos.BorrarCaducadosAsync(ahora, ct);
        await sesiones.BorrarCaducadasAsync(ahora, ct);
        return await KeysAsync(ct);
    }

    private async Task<IReadOnlyList<AvisoKey>> KeysAsync(CancellationToken ct)
    {
        var ahora = reloj.Ahora();
        var proximas = await keys.ProximasACaducarAsync(ahora, ahora + ApiKey.AvisoCaducidad, ct);
        if (proximas.Count == 0)
            return [];
        var entornos = (await proyectos.ListarAsync(ct))
            .SelectMany(p => p.Entornos.Select(e => (Proyecto: p.Clave, Entorno: e)))
            .ToDictionary(x => x.Entorno.Id);
        return proximas.Where(k => entornos.ContainsKey(k.EntornoId)).Select(Ver).ToList();

        AvisoKey Ver(ApiKey key)
        {
            var (proyecto, entorno) = entornos[key.EntornoId];
            return new(proyecto, entorno.Nombre, key.Nombre, key.Expira!.Value, key.UltimoUso);
        }
    }
}
