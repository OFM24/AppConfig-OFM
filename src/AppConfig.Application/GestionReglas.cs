using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public sealed record ReglasVisibles(int Version, IReadOnlyList<Regla> Reglas, IReadOnlyList<ProblemaEntorno> Problemas);

public sealed record ProblemaEntorno(string Entorno, string Mensaje);

/// <summary>Reglas por clave de un proyecto. Las define un administrador y se comprueban al publicar.</summary>
public class GestionReglas(
    Acceso acceso,
    IReglasRepository reglas,
    IConfiguracionRepository configuraciones,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    IEsquemasJson esquemas,
    Publicador publicador,
    TimeProvider reloj
)
{
    public async Task<ReglasVisibles> VerAsync(Guid actor, string clave, CancellationToken ct = default)
    {
        await acceso.AdministradorAsync(actor, ct);
        var proyecto = await acceso.ProyectoAsync(clave, ct);
        return await VerAsync(proyecto, await reglas.ObtenerAsync(proyecto.Id, ct), ct);
    }

    /// <summary>Sustituye todas las reglas. Se admiten aunque algún entorno ya las incumpla: se devuelve la lista de problemas.</summary>
    public async Task<ReglasVisibles> CambiarAsync(
        Guid actor,
        string clave,
        int versionEsperada,
        IReadOnlyCollection<Regla> nuevas,
        CancellationToken ct = default
    )
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        var proyecto = await acceso.ProyectoAsync(clave, ct);
        var actuales = await reglas.ObtenerAsync(proyecto.Id, ct);
        if (actuales is null)
            reglas.Agregar(actuales = new ReglasProyecto(proyecto.Id));
        actuales.Cambiar(nuevas, versionEsperada);
        foreach (var esquema in actuales.Reglas.Select(r => r.Esquema).OfType<string>())
            esquemas.Comprobar(esquema);
        auditoria.Agregar(new(admin.Nombre, "reglas.cambiadas", proyecto.Clave, $"{actuales.Reglas.Count} reglas", reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return await VerAsync(proyecto, actuales, ct);
    }

    private async Task<ReglasVisibles> VerAsync(Proyecto proyecto, ReglasProyecto? actuales, CancellationToken ct)
    {
        var todas = await configuraciones.ObtenerAsync(proyecto.Entornos.Select(e => e.Id).ToArray(), ct);
        var configuracionBase = todas.Single(c => c.EntornoId == proyecto.Base.Id);
        var problemas = proyecto.Entornos.OrderBy(e => e.Orden).SelectMany(ProblemasDe).ToList();
        return new(actuales?.Version ?? 0, actuales?.Reglas ?? [], problemas);

        IEnumerable<ProblemaEntorno> ProblemasDe(Entorno entorno)
        {
            var propia = entorno.EsBase ? null : todas.Single(c => c.EntornoId == entorno.Id);
            return publicador.ProblemasDe(actuales, configuracionBase, propia).Select(p => new ProblemaEntorno(entorno.Nombre, p));
        }
    }
}
