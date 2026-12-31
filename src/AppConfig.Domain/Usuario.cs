using System.Security.Cryptography;

namespace AppConfig.Domain;

public enum Nivel
{
    Lector = 1,
    Editor = 2,
}

/// <summary>Persona que gestiona configuraciones. Sus permisos son por entorno; un administrador los tiene todos.</summary>
public class Usuario
{
    public const int NombreMaximo = 50;
    public const int PasswordMinimo = 12;
    public const int PasswordMaximo = 200;
    public const int CodigosRecuperacion = 10;
    private readonly List<Permiso> _permisos = [];

    private Usuario() { }

    /// <param name="passwordHash">Vacío si la cuenta solo entra por el SSO.</param>
    public Usuario(string nombre, string passwordHash, bool esAdmin, DateTime ahoraUtc) =>
        (Nombre, PasswordHash, EsAdmin, FechaCreado) = (Textos.Slug(nombre, "Nombre de usuario"), passwordHash, esAdmin, ahoraUtc);

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Nombre { get; private set; } = null!;
    public string PasswordHash { get; private set; } = null!;
    public bool EsAdmin { get; private set; }
    public bool Activo { get; private set; } = true;

    /// <summary>Identificador en el SSO, si está vinculada.</summary>
    public string? SsoId { get; private set; }

    /// <summary>Secreto TOTP cifrado. No cuenta hasta que se confirma con un código.</summary>
    public string? TotpCifrado { get; private set; }
    public bool TieneSegundoFactor { get; private set; }
    public long? TotpUltimoPaso { get; private set; }

    /// <summary>Hashes de los que quedan por usar, separados por espacios.</summary>
    public string? Recuperacion { get; private set; }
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
        if (nivel is { } n && !Enum.IsDefined(n))
            throw new DominioException("El nivel de permiso no existe.");
        var actual = _permisos.SingleOrDefault(p => p.EntornoId == entornoId);
        if (nivel is not { } nuevo)
            _permisos.RemoveAll(p => p == actual);
        else if (actual is null)
            _permisos.Add(new Permiso(Id, entornoId, nuevo));
        else
            actual.Cambiar(nuevo);
    }

    public void CambiarEstado(bool esAdmin, bool activo) => (EsAdmin, Activo) = (esAdmin, activo);

    public void CambiarPassword(string hash) => PasswordHash = hash;

    public void VincularSso(string? ssoId)
    {
        if (ssoId is null && PasswordHash.Length == 0)
            throw new DominioException("Pon antes una contraseña: si no, la cuenta no podría entrar.");
        SsoId = ssoId;
    }

    /// <summary>Guarda un secreto nuevo, pendiente de confirmar.</summary>
    public void PrepararSegundoFactor(string totpCifrado)
    {
        if (TieneSegundoFactor)
            throw new ConflictoException("Ya tienes activado el segundo factor.");
        (TotpCifrado, TotpUltimoPaso) = (totpCifrado, null);
    }

    /// <summary>Lo activa y devuelve los códigos de recuperación, que no se podrán volver a ver.</summary>
    public IReadOnlyList<string> ActivarSegundoFactor(long paso)
    {
        if (TieneSegundoFactor || TotpCifrado is null)
            throw new ConflictoException("No hay ningún segundo factor pendiente de activar.");
        var codigos = Enumerable
            .Range(0, CodigosRecuperacion)
            .Select(_ => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)))
            .ToList();
        (TieneSegundoFactor, TotpUltimoPaso, Recuperacion) = (true, paso, string.Join(' ', codigos.Select(Credenciales.Hash)));
        return codigos;
    }

    public void UsarPaso(long paso) => TotpUltimoPaso = paso;

    /// <summary>Gasta un código de recuperación. Devuelve false si no es válido.</summary>
    public bool UsarRecuperacion(string codigo)
    {
        var quedan = (Recuperacion ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!quedan.Remove(Credenciales.Hash(codigo.Trim().ToLowerInvariant())))
            return false;
        Recuperacion = string.Join(' ', quedan);
        return true;
    }

    public void QuitarSegundoFactor() => (TieneSegundoFactor, TotpCifrado, TotpUltimoPaso, Recuperacion) = (false, null, null, null);

    public void Recifrar(Func<string, string> recifrar) => TotpCifrado = TotpCifrado is null ? null : recifrar(TotpCifrado);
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
