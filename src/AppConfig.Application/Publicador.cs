using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Versión vigente tras publicar, o la propuesta creada si el entorno necesita aprobación.</summary>
public sealed record ResultadoPublicacion(int Version, Guid? Propuesta = null);

/// <param name="Nombre">El que aparece en el historial.</param>
/// <param name="Responsable">Usuario que está detrás, y que no puede aprobar el cambio.</param>
public sealed record Autoria(string Nombre, string Responsable);

/// <summary>
/// Único camino por el que cambia una configuración, venga de una persona, de una API key o de una propuesta. Comprueba tipos, reglas y
/// referencias. Los permisos los comprueba antes quien llama.
/// </summary>
public class Publicador(IConfiguracionRepository configuraciones, IReglasRepository reglas, IPropuestaRepository propuestas, IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo, ICifrador cifrador, IEsquemasJson esquemas, INotificadorCambios notificador, TimeProvider reloj)
{
    /// <param name="versionEsperada">Null: la vigente, sea cual sea.</param>
    /// <param name="cambios">Recibe la configuración vigente.</param>
    /// <param name="detalle">Lo que se añade en la auditoría, por ejemplo de dónde vienen los cambios.</param>
    public async Task<ResultadoPublicacion> PublicarAsync(Proyecto proyecto, Entorno entorno, int? versionEsperada, Func<Configuracion, IReadOnlyList<Cambio>> cambios,
        Autoria autoria, string? comentario, string accion = "config.publicada", string detalle = "", CancellationToken ct = default)
    {
        var todas = await CargarAsync(proyecto, entorno, ct);
        var vigente = todas.Single(c => c.EntornoId == entorno.Id);
        var lista = cambios(vigente);
        var esperada = versionEsperada ?? vigente.Version;
        var destino = entorno.Protegido ? vigente.Copiar() : vigente; // Una propuesta solo se ensaya.
        var version = await AplicarAsync(proyecto, entorno, todas, destino, c => c.Aplicar(lista, esperada, autoria.Nombre, comentario, reloj.Ahora()), ct);
        if (version is null) return new(vigente.Version);
        if (!entorno.Protegido) return new(await GuardarAsync(proyecto, entorno, version, accion, autoria.Nombre, detalle.Length > 0 ? ", " + detalle : "", ct));

        var propuesta = new Propuesta(entorno.Id, vigente.Version, lista, autoria.Nombre, autoria.Responsable, comentario, reloj.Ahora());
        propuestas.Agregar(propuesta);
        auditoria.Agregar(new(autoria.Nombre, "propuesta.creada", Ambito(proyecto, entorno), detalle.Length > 0 && propuesta.Comentario is { } motivo ? $"{detalle}: {motivo}" : propuesta.Comentario, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return new(vigente.Version, propuesta.Id);
    }

    public async Task<int> AprobarAsync(Proyecto proyecto, Entorno entorno, Propuesta propuesta, string revisor, CancellationToken ct)
    {
        propuesta.Aprobar(revisor, reloj.Ahora());
        var todas = await CargarAsync(proyecto, entorno, ct);
        var vigente = todas.Single(c => c.EntornoId == entorno.Id);
        var vista = await configuraciones.ObtenerVersionAsync(entorno.Id, propuesta.VersionBase, ct);
        var version = await AplicarAsync(proyecto, entorno, todas, vigente, c => c.Aplicar(propuesta, vista, reloj.Ahora()), ct);
        if (version is not null) return await GuardarAsync(proyecto, entorno, version, "propuesta.aprobada", revisor, $" de {propuesta.Autor}", ct);
        await trabajo.GuardarAsync(ct);
        return vigente.Version;
    }

    /// <summary>Problemas que tiene ahora cada entorno, para mostrarlos al cambiar las reglas.</summary>
    internal IReadOnlyList<string> Problemas(ReglasProyecto? normas, Configuracion configuracionBase, Configuracion? propia)
    {
        var (valores, referencias) = Resolucion.Resolver(configuracionBase, propia, cifrador, tolerante: true);
        return [.. referencias, .. Incumplimientos(normas, valores, propia is not null)];
    }

    private IEnumerable<string> Incumplimientos(ReglasProyecto? normas, IReadOnlyDictionary<string, (TipoEntrada, string?)> valores, bool exigirObligatorias) =>
        normas?.Incumplimientos(valores, exigirObligatorias, esquemas.Cumple) ?? [];

    private async Task<VersionConfiguracion?> AplicarAsync(Proyecto proyecto, Entorno entorno, IReadOnlyList<Configuracion> todas, Configuracion destino,
        Func<Configuracion, VersionConfiguracion?> aplicar, CancellationToken ct)
    {
        var normas = await reglas.ObtenerAsync(proyecto.Id, ct);
        var antes = Evaluar(todas);
        var previas = destino.Entradas;
        if (aplicar(destino) is not { } version) return null;
        var resultado = todas.Select(c => c.EntornoId == destino.EntornoId ? destino : c).ToList();
        var configuracionBase = Base(resultado);
        if (!entorno.EsBase && version.Entradas.Except(previas).FirstOrDefault(e => e.Tipo == TipoEntrada.Excluida && !configuracionBase.Entradas.Any(b => Entrada.Comparador.Equals(b.Clave, e.Clave))) is { } sobrante)
            throw new DominioException($"'{sobrante.Clave}' no está en la base: no hay nada que excluir.");
        Herencia.ComprobarTipos(configuracionBase, resultado.Where(c => c != configuracionBase));

        foreach (var (id, problemas) in Evaluar(resultado))
        {
            // En el entorno que se publica deben cumplirse todas las reglas. Lo que ya estaba mal en los demás, o una referencia que ya no resolvía, no impide publicar.
            var nuevos = problemas.Reglas.Except(id == entorno.Id ? [] : antes[id].Reglas).Concat(problemas.Referencias.Except(antes[id].Referencias)).Take(5).ToList();
            if (nuevos.Count == 0) continue;
            var nombre = proyecto.Entornos.Single(e => e.Id == id).Nombre;
            throw new DominioException($"{(id == entorno.Id ? "" : $"Afecta a {nombre}: ")}{string.Join(" ", nuevos)}");
        }
        return version;

        Configuracion Base(IEnumerable<Configuracion> lista) => lista.Single(c => c.EntornoId == proyecto.Base.Id);
        Dictionary<Guid, (List<string> Reglas, IReadOnlyList<string> Referencias)> Evaluar(IReadOnlyList<Configuracion> lista) => lista.ToDictionary(c => c.EntornoId, c =>
        {
            var propia = c.EntornoId == proyecto.Base.Id ? null : c;
            var (valores, referencias) = Resolucion.Resolver(Base(lista), propia, cifrador, tolerante: true);
            return (Incumplimientos(normas, valores, propia is not null).ToList(), referencias);
        });
    }

    private async Task<int> GuardarAsync(Proyecto proyecto, Entorno entorno, VersionConfiguracion version, string accion, string autor, string detalle, CancellationToken ct)
    {
        configuraciones.AgregarVersion(version);
        auditoria.Agregar(new(autor, accion, Ambito(proyecto, entorno), $"v{version.Numero}{detalle}" + (version.Comentario is null ? "" : ": " + version.Comentario), reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        notificador.Avisar(proyecto.Id);
        return version.Numero;
    }

    /// <summary>Cambiar la base afecta a todos los entornos; cambiar otro, solo a la relación con la base.</summary>
    private Task<IReadOnlyList<Configuracion>> CargarAsync(Proyecto proyecto, Entorno entorno, CancellationToken ct) =>
        configuraciones.ObtenerAsync(entorno.EsBase ? proyecto.Entornos.Select(e => e.Id).ToArray() : [entorno.Id, proyecto.Base.Id], ct);

    private static string Ambito(Proyecto proyecto, Entorno entorno) => $"{proyecto.Clave}/{entorno.Nombre}";
}
