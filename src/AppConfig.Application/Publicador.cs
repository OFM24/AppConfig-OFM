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
public class Publicador(
    IProyectoRepository proyectos,
    IConfiguracionRepository configuraciones,
    IReglasRepository reglas,
    IPropuestaRepository propuestas,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    ICifrador cifrador,
    IEsquemasJson esquemas,
    INotificadorCambios notificador,
    TimeProvider reloj
)
{
    private const int ProblemasMostrados = 5;

    /// <param name="versionEsperada">Null: la vigente, sea cual sea.</param>
    /// <param name="cambios">Recibe la configuración vigente.</param>
    /// <param name="detalle">Lo que se añade en la auditoría, por ejemplo de dónde vienen los cambios.</param>
    public async Task<ResultadoPublicacion> PublicarAsync(
        Proyecto proyecto,
        Entorno entorno,
        int? versionEsperada,
        Func<Configuracion, IReadOnlyList<Cambio>> cambios,
        Autoria autoria,
        string? comentario,
        string accion = "config.publicada",
        string detalle = "",
        CancellationToken ct = default
    )
    {
        var leido = await LeerAsync(proyecto, entorno, ct);
        var vigente = leido.Vigente;
        var versionVigente = vigente.Version;
        var lista = cambios(vigente);
        var esperada = versionEsperada ?? versionVigente;
        var destino = entorno.Protegido ? vigente.Copiar() : vigente; // Una propuesta solo se ensaya.

        var version = Aplicar(leido, destino, c => c.Aplicar(lista, esperada, autoria.Nombre, comentario, reloj.Ahora()));
        if (version is null)
            return new(versionVigente);
        if (!entorno.Protegido)
        {
            var origen = detalle.Length > 0 ? ", " + detalle : "";
            return new(await GuardarAsync(leido, version, accion, autoria.Nombre, origen, ct));
        }

        var propuesta = new Propuesta(entorno.Id, versionVigente, lista, autoria.Nombre, autoria.Responsable, comentario, reloj.Ahora());
        var motivo = detalle.Length > 0 && propuesta.Comentario is not null ? $"{detalle}: {propuesta.Comentario}" : propuesta.Comentario;
        propuestas.Agregar(propuesta);
        auditoria.Agregar(new(autoria.Nombre, "propuesta.creada", leido.Ambito, motivo, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return new(versionVigente, propuesta.Id);
    }

    public async Task<int> AprobarAsync(Proyecto proyecto, Entorno entorno, Propuesta propuesta, string revisor, CancellationToken ct)
    {
        propuesta.Aprobar(revisor, reloj.Ahora());
        var leido = await LeerAsync(proyecto, entorno, ct);
        var vista = await configuraciones.ObtenerVersionAsync(entorno.Id, propuesta.VersionBase, ct);
        var version = Aplicar(leido, leido.Vigente, c => c.Aplicar(propuesta, vista, reloj.Ahora()));
        if (version is not null)
            return await GuardarAsync(leido, version, "propuesta.aprobada", revisor, $" de {propuesta.Autor}", ct);
        await trabajo.GuardarAsync(ct);
        return leido.Vigente.Version;
    }

    /// <summary>Problemas que tiene ahora un entorno, para mostrarlos al cambiar las reglas.</summary>
    /// <param name="propia">Null si se pregunta por la base.</param>
    internal IReadOnlyList<string> ProblemasDe(ReglasProyecto? normas, Configuracion configuracionBase, Configuracion? propia)
    {
        var problemas = Evaluar(normas, configuracionBase, propia);
        return [.. problemas.Referencias, .. problemas.Reglas];
    }

    /// <summary>Lo que se ha tenido en cuenta para decidir si un cambio es válido.</summary>
    private sealed record Leido(Proyecto Proyecto, Entorno Entorno, IReadOnlyList<Configuracion> Configuraciones, ReglasProyecto? Reglas)
    {
        /// <summary>Las que había al leerlas: publicar cambia la del entorno.</summary>
        public IReadOnlyDictionary<Guid, int> Versiones { get; } = Configuraciones.ToDictionary(c => c.EntornoId, c => c.Version);
        public int VersionReglas { get; } = Reglas?.Version ?? 0;
        public Configuracion Vigente => Configuraciones.Single(c => c.EntornoId == Entorno.Id);
        public string Ambito => $"{Proyecto.Clave}/{Entorno.Nombre}";
    }

    private sealed record Problemas(IReadOnlyList<string> Reglas, IReadOnlyList<string> Referencias);

    /// <summary>Cambiar la base afecta a todos los entornos; cambiar otro, solo a la relación con la base.</summary>
    private async Task<Leido> LeerAsync(Proyecto proyecto, Entorno entorno, CancellationToken ct)
    {
        Guid[] afectados = entorno.EsBase ? [.. proyecto.Entornos.Select(e => e.Id)] : [entorno.Id, proyecto.Base.Id];
        var normas = await reglas.ObtenerAsync(proyecto.Id, ct);
        return new(proyecto, entorno, await configuraciones.ObtenerAsync(afectados, ct), normas);
    }

    /// <summary>Aplica el cambio en memoria y comprueba el resultado. Devuelve null si no cambia nada.</summary>
    /// <param name="destino">La configuración vigente, o una copia para ensayar.</param>
    private VersionConfiguracion? Aplicar(Leido leido, Configuracion destino, Func<Configuracion, VersionConfiguracion?> aplicar)
    {
        var antes = EvaluarTodas(leido, leido.Configuraciones);
        var previas = destino.Entradas;
        if (aplicar(destino) is not { } version)
            return null;

        var resultado = leido.Configuraciones.Select(c => c.EntornoId == destino.EntornoId ? destino : c).ToList();
        var configuracionBase = BaseDe(leido.Proyecto, resultado);
        if (!leido.Entorno.EsBase)
            ComprobarExclusiones(version.Entradas.Except(previas), configuracionBase);
        Herencia.ComprobarTipos(configuracionBase, resultado.Where(c => c != configuracionBase));
        ComprobarProblemas(leido, antes, EvaluarTodas(leido, resultado));
        return version;
    }

    private static void ComprobarExclusiones(IEnumerable<Entrada> nuevas, Configuracion configuracionBase)
    {
        var enBase = configuracionBase.Entradas.Select(e => e.Clave).ToHashSet(Entrada.Comparador);
        if (nuevas.FirstOrDefault(e => e.Tipo == TipoEntrada.Excluida && !enBase.Contains(e.Clave)) is { } sobrante)
            throw new DominioException($"'{sobrante.Clave}' no está en la base: no hay nada que excluir.");
    }

    /// <summary>
    /// En el entorno que se publica deben cumplirse todas las reglas. Lo que ya estaba mal en los demás, o una referencia que ya no
    /// resolvía, no impide publicar.
    /// </summary>
    private static void ComprobarProblemas(Leido leido, Dictionary<Guid, Problemas> antes, Dictionary<Guid, Problemas> despues)
    {
        foreach (var (id, problemas) in despues)
        {
            var esElPublicado = id == leido.Entorno.Id;
            var incumplidas = esElPublicado ? problemas.Reglas : problemas.Reglas.Except(antes[id].Reglas);
            var rotas = problemas.Referencias.Except(antes[id].Referencias);
            var nuevos = incumplidas.Concat(rotas).Take(ProblemasMostrados).ToList();
            if (nuevos.Count == 0)
                continue;
            var donde = esElPublicado ? "" : $"Afecta a {leido.Proyecto.Entornos.Single(e => e.Id == id).Nombre}: ";
            throw new DominioException(donde + string.Join(" ", nuevos));
        }
    }

    private Dictionary<Guid, Problemas> EvaluarTodas(Leido leido, IReadOnlyList<Configuracion> todas)
    {
        var configuracionBase = BaseDe(leido.Proyecto, todas);
        return todas.ToDictionary(c => c.EntornoId, c => Evaluar(leido.Reglas, configuracionBase, c == configuracionBase ? null : c));
    }

    private Problemas Evaluar(ReglasProyecto? normas, Configuracion configuracionBase, Configuracion? propia)
    {
        var (valores, referencias) = Resolucion.Resolver(configuracionBase, propia, cifrador, tolerante: true);
        var incumplidas = normas?.Incumplimientos(valores, exigirObligatorias: propia is not null, esquemas.Cumple) ?? [];
        return new([.. incumplidas], referencias);
    }

    private static Configuracion BaseDe(Proyecto proyecto, IEnumerable<Configuracion> todas) =>
        todas.Single(c => c.EntornoId == proyecto.Base.Id);

    private async Task<int> GuardarAsync(
        Leido leido,
        VersionConfiguracion version,
        string accion,
        string autor,
        string detalle,
        CancellationToken ct
    )
    {
        configuraciones.AgregarVersion(version);
        var comentario = version.Comentario is null ? "" : ": " + version.Comentario;
        auditoria.Agregar(new(autor, accion, leido.Ambito, $"v{version.Numero}{detalle}{comentario}", reloj.Ahora()));
        await trabajo.EnExclusivaAsync(
            Cerrojo.Publicar(leido.Proyecto.Id),
            async () =>
            {
                await ComprobarQueSigueIgualAsync(leido, ct);
                await trabajo.GuardarAsync(ct);
            },
            ct
        );
        notificador.Avisar(leido.Proyecto.Id);
        return version.Numero;
    }

    /// <summary>
    /// Los tipos y las reglas dependen también de otras configuraciones. Si alguna ha cambiado desde que se leyó, lo comprobado ya no vale:
    /// un secreto de la base podría quedar en claro en otro entorno. Tampoco vale si el entorno se acaba de proteger: faltaría aprobarlo.
    /// </summary>
    private async Task ComprobarQueSigueIgualAsync(Leido leido, CancellationToken ct)
    {
        var ahora = await configuraciones.VersionesVigentesAsync([.. leido.Versiones.Keys], ct);
        var mismas = leido.Versiones.All(v => ahora.TryGetValue(v.Key, out var version) && version == v.Value);
        var protegido = (await proyectos.ProtegidosAsync(ct)).Any(e => e.Id == leido.Entorno.Id);
        if (
            !mismas
            || protegido != leido.Entorno.Protegido
            || await reglas.VersionVigenteAsync(leido.Proyecto.Id, ct) != leido.VersionReglas
        )
            throw new ConflictoException("Otra persona ha hecho un cambio a la vez. Recarga y vuelve a intentarlo.");
    }
}
