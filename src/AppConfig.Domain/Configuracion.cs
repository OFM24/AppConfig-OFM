namespace AppConfig.Domain;

/// <summary>
/// Configuración vigente de un entorno: solo lo que ese entorno define, sin lo heredado.
/// Cualquier cambio produce una <see cref="VersionConfiguracion"/> nueva; las anteriores no se tocan.
/// </summary>
public class Configuracion
{
    public const int EntradasMaximo = 500;

    private Configuracion() { }

    public Configuracion(Guid entornoId) => EntornoId = entornoId;

    public Guid EntornoId { get; private set; }

    /// <summary>0 mientras no se haya publicado nada.</summary>
    public int Version { get; private set; }
    public IReadOnlyList<Entrada> Entradas { get; private set; } = [];

    /// <summary>Publica los cambios juntos. Devuelve null si no cambia nada.</summary>
    /// <param name="versionEsperada">La que veía el autor: si ya no es la vigente, pisaría cambios de otro.</param>
    public VersionConfiguracion? Aplicar(
        IReadOnlyCollection<Cambio> cambios,
        int versionEsperada,
        string autor,
        string? comentario,
        DateTime ahoraUtc
    )
    {
        if (cambios.GroupBy(c => c.Clave, Entrada.Comparador).FirstOrDefault(g => g.Count() > 1) is { } repetida)
            throw new DominioException($"La clave '{repetida.Key}' aparece más de una vez.");
        var nuevas = Entradas.ToDictionary(e => e.Clave, Entrada.Comparador);
        foreach (var cambio in cambios)
        {
            nuevas.Remove(cambio.Clave); // Quitar y volver a poner conserva las mayúsculas que ha escrito el autor.
            if (cambio.Entrada is not null)
                nuevas.Add(cambio.Clave, cambio.Entrada);
        }
        return Publicar(nuevas.Values, versionEsperada, autor, comentario, ahoraUtc);
    }

    /// <summary>Para ensayar un cambio sin aplicarlo.</summary>
    public Configuracion Copiar() => new(EntornoId) { Version = Version, Entradas = Entradas };

    /// <summary>Cambios que llevan de lo vigente a esa versión. Volver atrás es publicarlos: el historial nunca se reescribe.</summary>
    public IReadOnlyList<Cambio> CambiosHasta(VersionConfiguracion destino)
    {
        if (destino.EntornoId != EntornoId)
            throw new DominioException("La versión pertenece a otro entorno.");
        return destino
            .Entradas.Except(Entradas)
            .Select(Cambio.Definir)
            .Concat(
                Entradas
                    .Where(e => !destino.Entradas.Any(d => Entrada.Comparador.Equals(d.Clave, e.Clave)))
                    .Select(e => Cambio.Quitar(e.Clave))
            )
            .ToList();
    }

    /// <summary>Publica una propuesta aprobada sobre la versión vigente, aunque se hayan cambiado otras claves desde que se hizo.</summary>
    /// <param name="vista">Versión que veía el autor. Null si aún no había ninguna.</param>
    public VersionConfiguracion? Aplicar(Propuesta propuesta, VersionConfiguracion? vista, DateTime ahoraUtc)
    {
        Entrada? Buscar(IReadOnlyList<Entrada>? entradas, string clave) =>
            entradas?.SingleOrDefault(e => Entrada.Comparador.Equals(e.Clave, clave));
        if (propuesta.Cambios.FirstOrDefault(c => Buscar(vista?.Entradas, c.Clave) != Buscar(Entradas, c.Clave)) is { } pisada)
            throw new ConflictoException(
                $"'{pisada.Clave}' ha cambiado desde que se hizo la propuesta. Recházala y haz otra con el valor actual."
            );
        return Aplicar(propuesta.Cambios, Version, propuesta.Autor, propuesta.Comentario, ahoraUtc);
    }

    /// <summary>Tras cambiar la clave maestra. No es un cambio de configuración: no crea ninguna versión.</summary>
    public void Recifrar(Func<Entrada, Entrada> recifrar) => Entradas = Entradas.Select(recifrar).ToList();

    private VersionConfiguracion? Publicar(
        IEnumerable<Entrada> entradas,
        int versionEsperada,
        string autor,
        string? comentario,
        DateTime ahoraUtc
    )
    {
        if (versionEsperada != Version)
            throw new ConflictoException(
                $"La configuración ha cambiado: la versión vigente es la {Version} y tus cambios parten de la {versionEsperada}."
            );
        var nuevas = entradas.OrderBy(e => e.Clave, Entrada.Comparador).ToList();
        if (nuevas.Count > EntradasMaximo)
            throw new DominioException($"Un entorno admite {EntradasMaximo} claves como máximo.");
        if (nuevas.SequenceEqual(Entradas))
            return null;
        var version = new VersionConfiguracion(EntornoId, Version + 1, nuevas, autor, comentario, ahoraUtc);
        (Entradas, Version) = (nuevas, version.Numero);
        return version;
    }
}

/// <summary>Copia completa de la configuración de un entorno, con su autoría. Su contenido no cambia; solo puede hacerlo el cifrado de los secretos.</summary>
public class VersionConfiguracion
{
    public const int ComentarioMaximo = 500;

    private VersionConfiguracion() { }

    internal VersionConfiguracion(
        Guid entornoId,
        int numero,
        IReadOnlyList<Entrada> entradas,
        string autor,
        string? comentario,
        DateTime fecha
    )
    {
        (EntornoId, Numero, Entradas, Autor, Fecha) = (entornoId, numero, entradas, autor, fecha);
        Comentario = Textos.Opcional(comentario, ComentarioMaximo, "Comentario");
    }

    public Guid EntornoId { get; private set; }
    public int Numero { get; private set; }
    public IReadOnlyList<Entrada> Entradas { get; private set; } = [];

    /// <summary>Nombre del usuario. Se copia para conservarlo aunque la cuenta desaparezca.</summary>
    public string Autor { get; private set; } = null!;
    public string? Comentario { get; private set; }
    public DateTime Fecha { get; private set; }

    /// <inheritdoc cref="Configuracion.Recifrar"/>
    public void Recifrar(Func<Entrada, Entrada> recifrar) => Entradas = Entradas.Select(recifrar).ToList();

    /// <summary>Qué cambió respecto a la versión anterior (null si es la primera).</summary>
    public IReadOnlyList<Diferencia> Comparar(VersionConfiguracion? anterior)
    {
        var antes = (anterior?.Entradas ?? []).ToDictionary(e => e.Clave, Entrada.Comparador);
        var ahora = Entradas.ToDictionary(e => e.Clave, Entrada.Comparador);
        return antes
            .Keys.Union(ahora.Keys, Entrada.Comparador)
            .Order(Entrada.Comparador)
            .Select(c => new Diferencia(c, antes.GetValueOrDefault(c), ahora.GetValueOrDefault(c)))
            .Where(d => d.Antes != d.Despues)
            .ToList();
    }
}

public sealed record Diferencia(string Clave, Entrada? Antes, Entrada? Despues);
