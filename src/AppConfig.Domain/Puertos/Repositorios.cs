namespace AppConfig.Domain.Puertos;

/// <summary>Guarda juntos todos los cambios hechos a través de los repositorios.</summary>
public interface IUnidadTrabajo
{
    /// <exception cref="ConflictoException">Otro cambio se ha adelantado o el elemento ya existe.</exception>
    Task GuardarAsync(CancellationToken ct = default);
}

public interface IProyectoRepository
{
    void Agregar(Proyecto proyecto);
    void Borrar(Proyecto proyecto);
    Task<IReadOnlyList<Proyecto>> ListarAsync(CancellationToken ct = default);
    Task<Proyecto?> BuscarAsync(string clave, CancellationToken ct = default);
    Task<Proyecto?> BuscarPorEntornoAsync(Guid entornoId, CancellationToken ct = default);
}

public interface IConfiguracionRepository
{
    void Agregar(Configuracion configuracion);
    void AgregarVersion(VersionConfiguracion version);

    /// <summary>Las lee en una sola consulta, para que base y entorno sean del mismo momento.</summary>
    Task<IReadOnlyList<Configuracion>> ObtenerAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default);

    /// <summary>Solo los números de versión, sin leer los valores.</summary>
    Task<IReadOnlyDictionary<Guid, int>> VersionesVigentesAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default);
    Task<VersionConfiguracion?> ObtenerVersionAsync(Guid entornoId, int numero, CancellationToken ct = default);

    /// <summary>De la más reciente a la más antigua, empezando por debajo de <paramref name="anterioresA"/>.</summary>
    Task<IReadOnlyList<ResumenVersion>> HistorialAsync(Guid entornoId, int? anterioresA, int maximo, CancellationToken ct = default);
}

public sealed record ResumenVersion(int Numero, string Autor, string? Comentario, DateTime Fecha);

public interface IUsuarioRepository
{
    void Agregar(Usuario usuario);
    Task<Usuario?> ObtenerAsync(Guid id, CancellationToken ct = default);
    Task<Usuario?> BuscarPorNombreAsync(string nombre, CancellationToken ct = default);
    Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct = default);
    Task<bool> HayAdministradorAsync(CancellationToken ct = default);
}

public interface IApiKeyRepository
{
    void Agregar(ApiKey key);
    Task<ApiKey?> ObtenerAsync(Guid id, CancellationToken ct = default);
    Task<ApiKey?> BuscarPorHashAsync(string hash, CancellationToken ct = default);
    Task<IReadOnlyList<ApiKey>> ListarAsync(Guid entornoId, CancellationToken ct = default);
    Task RegistrarUsoAsync(Guid id, DateTime ahoraUtc, CancellationToken ct = default);
}

public interface ISesionRepository
{
    void Agregar(Sesion sesion);
    Task<Sesion?> BuscarPorHashAsync(string hash, CancellationToken ct = default);
    Task CerrarAsync(string hash, CancellationToken ct = default);
    Task CerrarTodasAsync(Guid usuarioId, CancellationToken ct = default);
    Task BorrarCaducadasAsync(DateTime ahoraUtc, CancellationToken ct = default);
}

public interface IAuditoriaRepository
{
    void Agregar(RegistroAuditoria registro);
    Task<IReadOnlyList<RegistroAuditoria>> ListarAsync(long? anterioresA, int maximo, CancellationToken ct = default);
}
