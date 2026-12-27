namespace AppConfig.Domain;

public enum Nivel
{
    Lector = 1,
    Editor = 2
}

/// <summary>Persona que gestiona configuraciones. Sus permisos son por entorno; un administrador los tiene todos.</summary>
public class Usuario
{
    public const int NombreMaximo = 50;
    public const int PasswordMinimo = 12;
    public const int PasswordMaximo = 200;
    public const int FallosMaximo = 5;
    public static readonly TimeSpan DuracionBloqueo = TimeSpan.FromMinutes(15);
    private readonly List<Permiso> _permisos = [];

    private Usuario() { }

    public Usuario(string nombre, string passwordHash, bool esAdmin, DateTime ahoraUtc) =>
        (Nombre, PasswordHash, EsAdmin, FechaCreado) = (Textos.Slug(nombre, "Nombre de usuario"), passwordHash, esAdmin, ahoraUtc);

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Nombre { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public bool EsAdmin { get; private set; }
    public bool Activo { get; private set; } = true;
    public int Fallos { get; private set; }
    public DateTime? BloqueadoHasta { get; private set; }
    public DateTime FechaCreado { get; private set; }
    public IReadOnlyList<Permiso> Permisos => _permisos;

    public static void ValidarPassword(string? password)
    {
        if (password is null || password.Length is < PasswordMinimo or > PasswordMaximo)
            throw new DominioException($"La contraseña debe tener entre {PasswordMinimo} y {PasswordMaximo} caracteres.");
    }

    public Nivel? NivelEn(Guid entornoId) => EsAdmin ? Nivel.Editor : _permisos.SingleOrDefault(p => p.EntornoId == entornoId)?.Nivel;

    /// <param name="nivel">Null retira el permiso.</param>
    public void Conceder(Guid entornoId, Nivel? nivel)
    {
        if (nivel is { } n && !Enum.IsDefined(n)) throw new DominioException("El nivel de permiso no existe.");
        var actual = _permisos.SingleOrDefault(p => p.EntornoId == entornoId);
        if (nivel is null) { if (actual is not null) _permisos.Remove(actual); }
        else if (actual is null) _permisos.Add(new Permiso(Id, entornoId, nivel.Value));
        else actual.Cambiar(nivel.Value);
    }

    public void CambiarEstado(bool esAdmin, bool activo) => (EsAdmin, Activo) = (esAdmin, activo);

    public void CambiarPassword(string hash) => (PasswordHash, Fallos, BloqueadoHasta) = (hash, 0, null);

    public bool PuedeEntrar(DateTime ahoraUtc) => Activo && !(ahoraUtc < BloqueadoHasta);

    public void RegistrarAcceso() => (Fallos, BloqueadoHasta) = (0, null);

    public void RegistrarFallo(DateTime ahoraUtc)
    {
        if (++Fallos < FallosMaximo) return;
        (Fallos, BloqueadoHasta) = (0, ahoraUtc + DuracionBloqueo);
    }
}

public class Permiso
{
    private Permiso() { }
    internal Permiso(Guid usuarioId, Guid entornoId, Nivel nivel) => (UsuarioId, EntornoId, Nivel) = (usuarioId, entornoId, nivel);

    public Guid UsuarioId { get; private set; }
    public Guid EntornoId { get; private set; }
    public Nivel Nivel { get; private set; }
    internal void Cambiar(Nivel nivel) => Nivel = nivel;
}
