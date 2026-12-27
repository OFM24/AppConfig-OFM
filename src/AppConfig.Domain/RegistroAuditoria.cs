namespace AppConfig.Domain;

/// <summary>Quién hizo qué y cuándo. Guarda nombres y no referencias, para sobrevivir a lo que describe.</summary>
public class RegistroAuditoria
{
    public const int DetalleMaximo = 500;

    private RegistroAuditoria() { }

    public RegistroAuditoria(string autor, string accion, string? ambito, string? detalle, DateTime ahoraUtc) =>
        (Autor, Accion, Ambito, Detalle, Fecha) = (autor, accion, ambito, detalle?.Length > DetalleMaximo ? detalle[..DetalleMaximo] : detalle, ahoraUtc);

    public long Id { get; private set; }
    public string Autor { get; private set; } = null!;
    public string Accion { get; private set; } = null!;

    /// <summary>proyecto/entorno afectado, si lo hay.</summary>
    public string? Ambito { get; private set; }
    public string? Detalle { get; private set; }
    public DateTime Fecha { get; private set; }
}
