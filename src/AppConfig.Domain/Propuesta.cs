namespace AppConfig.Domain;

public enum EstadoPropuesta
{
    Pendiente = 1,
    Aprobada = 2,
    Rechazada = 3,
    Retirada = 4,
}

/// <summary>Cambio en un entorno protegido que espera a que lo apruebe otra persona. Su contenido no se puede modificar.</summary>
public class Propuesta
{
    private Propuesta() { }

    /// <param name="responsable">Persona que no puede aprobarla: quien la hace o, si llega con una API key, quien creó la key.</param>
    public Propuesta(
        Guid entornoId,
        int versionBase,
        IReadOnlyList<Cambio> cambios,
        string autor,
        string responsable,
        string? comentario,
        DateTime ahoraUtc
    )
    {
        (EntornoId, VersionBase, Cambios, Autor, Responsable, Fecha) = (entornoId, versionBase, cambios, autor, responsable, ahoraUtc);
        Comentario = Textos.Opcional(comentario, VersionConfiguracion.ComentarioMaximo, "Comentario");
    }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EntornoId { get; private set; }

    /// <summary>Versión que veía el autor.</summary>
    public int VersionBase { get; private set; }
    public IReadOnlyList<Cambio> Cambios { get; private set; } = [];
    public string Autor { get; private set; } = null!;
    public string Responsable { get; private set; } = null!;
    public string? Comentario { get; private set; }
    public DateTime Fecha { get; private set; }
    public EstadoPropuesta Estado { get; private set; } = EstadoPropuesta.Pendiente;
    public string? Revisor { get; private set; }
    public DateTime? FechaRevision { get; private set; }

    public void Aprobar(string revisor, DateTime ahoraUtc)
    {
        if (EsDe(revisor))
            throw new AccesoDenegadoException("Debe aprobarla otra persona.");
        Cerrar(EstadoPropuesta.Aprobada, revisor, ahoraUtc);
    }

    public void Rechazar(string revisor, DateTime ahoraUtc) =>
        Cerrar(EsDe(revisor) ? EstadoPropuesta.Retirada : EstadoPropuesta.Rechazada, revisor, ahoraUtc);

    public bool EsDe(string usuario) => string.Equals(Responsable, usuario, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tras cambiar la clave maestra: el contenido es el mismo con otro cifrado.</summary>
    public void Recifrar(Func<Entrada, Entrada> recifrar) =>
        Cambios = Cambios.Select(c => c.Entrada is null ? c : c with { Entrada = recifrar(c.Entrada) }).ToList();

    private void Cerrar(EstadoPropuesta estado, string revisor, DateTime ahoraUtc)
    {
        if (Estado != EstadoPropuesta.Pendiente)
            throw new ConflictoException("Esta propuesta ya está cerrada.");
        (Estado, Revisor, FechaRevision) = (estado, revisor, ahoraUtc);
    }
}
