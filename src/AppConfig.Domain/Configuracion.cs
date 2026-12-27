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
    public VersionConfiguracion? Aplicar(IReadOnlyCollection<Cambio> cambios, int versionEsperada, string autor, string? comentario, DateTime ahoraUtc)
    {
        if (cambios.GroupBy(c => c.Clave, Entrada.Comparador).FirstOrDefault(g => g.Count() > 1) is { } repetida)
            throw new DominioException($"La clave '{repetida.Key}' aparece más de una vez.");
        var nuevas = Entradas.ToDictionary(e => e.Clave, Entrada.Comparador);
        foreach (var cambio in cambios)
        {
            nuevas.Remove(cambio.Clave); // Quitar y volver a poner conserva las mayúsculas que ha escrito el autor.
            if (cambio.Entrada is not null) nuevas.Add(cambio.Clave, cambio.Entrada);
        }
        return Publicar(nuevas.Values, versionEsperada, autor, comentario, ahoraUtc);
    }

    /// <summary>Vuelve al contenido de una versión anterior creando otra nueva: el historial nunca se reescribe.</summary>
    public VersionConfiguracion? Revertir(VersionConfiguracion destino, int versionEsperada, string autor, string? comentario, DateTime ahoraUtc)
    {
        if (destino.EntornoId != EntornoId) throw new DominioException("La versión pertenece a otro entorno.");
        return Publicar(destino.Entradas, versionEsperada, autor, comentario ?? $"Vuelve a la versión {destino.Numero}", ahoraUtc);
    }

    private VersionConfiguracion? Publicar(IEnumerable<Entrada> entradas, int versionEsperada, string autor, string? comentario, DateTime ahoraUtc)
    {
        if (versionEsperada != Version)
            throw new ConflictoException($"La configuración ha cambiado: la versión vigente es la {Version} y tus cambios parten de la {versionEsperada}.");
        var nuevas = entradas.OrderBy(e => e.Clave, Entrada.Comparador).ToList();
        if (nuevas.Count > EntradasMaximo) throw new DominioException($"Un entorno admite {EntradasMaximo} claves como máximo.");
        if (nuevas.SequenceEqual(Entradas)) return null;
        var version = new VersionConfiguracion(EntornoId, Version + 1, nuevas, autor, comentario, ahoraUtc);
        (Entradas, Version) = (nuevas, version.Numero);
        return version;
    }
}

/// <summary>Copia completa e inmutable de la configuración de un entorno, con su autoría.</summary>
public class VersionConfiguracion
{
    public const int ComentarioMaximo = 500;

    private VersionConfiguracion() { }

    internal VersionConfiguracion(Guid entornoId, int numero, IReadOnlyList<Entrada> entradas, string autor, string? comentario, DateTime fecha)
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

    /// <summary>Qué cambió respecto a la versión anterior (null si es la primera).</summary>
    public IReadOnlyList<Diferencia> Comparar(VersionConfiguracion? anterior)
    {
        var antes = (anterior?.Entradas ?? []).ToDictionary(e => e.Clave, Entrada.Comparador);
        var ahora = Entradas.ToDictionary(e => e.Clave, Entrada.Comparador);
        return antes.Keys.Union(ahora.Keys, Entrada.Comparador).Order(Entrada.Comparador)
            .Select(c => new Diferencia(c, antes.GetValueOrDefault(c), ahora.GetValueOrDefault(c)))
            .Where(d => d.Antes != d.Despues).ToList();
    }
}

public sealed record Diferencia(string Clave, Entrada? Antes, Entrada? Despues);
