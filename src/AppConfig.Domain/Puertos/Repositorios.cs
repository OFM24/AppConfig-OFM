namespace AppConfig.Domain.Puertos;

/// <summary>
/// Guarda juntos, o no guarda ninguno, todos los cambios hechos a través de los repositorios. Hasta entonces no se escribe nada. Solo se
/// salen de aquí la limpieza de lo caducado y los registros de uso, que lo dicen: se escriben al momento.
/// </summary>
public interface IUnidadTrabajo
{
    /// <exception cref="ConflictoException">Otro cambio se ha adelantado o el elemento ya existe.</exception>
    Task GuardarAsync(CancellationToken ct = default);

    /// <summary>
    /// Ejecuta la acción de una en una por cada cerrojo, en una transacción que se confirma al terminar. Si falla, no se guarda nada. La acción
    /// debe limitarse a leer sin seguimiento, comprobar y guardar: si se corta la conexión, se repite.
    /// </summary>
    /// <exception cref="ConflictoException">Otro cambio se ha adelantado o el elemento ya existe.</exception>
    Task EnExclusivaAsync(Cerrojo cerrojo, Func<Task> accion, CancellationToken ct = default);

    /// <summary>Descarta los cambios sin guardar y suelta lo leído.</summary>
    void Olvidar();
}

/// <summary>Lo que nadie más puede cambiar mientras se comprueba y se guarda una regla que abarca varios elementos.</summary>
public sealed record Cerrojo
{
    private Cerrojo() { }

    /// <summary>Las publicaciones de un mismo proyecto: la base y los demás entornos deben encajar entre sí.</summary>
    public static Cerrojo Publicar(Guid proyectoId) => new() { ProyectoId = proyectoId };

    /// <summary>Quién administra y quién edita cada entorno protegido.</summary>
    public static Cerrojo Plantilla { get; } = new() { TodosLosUsuarios = true };

    /// <summary>Lo mismo, y además ninguna publicación del proyecto: las que estén a medias se habían comprobado sin la protección.</summary>
    public static Cerrojo Proteger(Guid proyectoId) => new() { TodosLosUsuarios = true, ProyectoId = proyectoId };

    /// <summary>Una cuenta: ni se cambia su contraseña ni se desactiva mientras se le abre una sesión.</summary>
    public static Cerrojo Cuenta(Guid usuarioId) => new() { UsuarioId = usuarioId };

    public bool TodosLosUsuarios { get; private init; }
    public Guid? UsuarioId { get; private init; }
    public Guid? ProyectoId { get; private init; }
}

public interface IProyectoRepository
{
    void Agregar(Proyecto proyecto);
    void Borrar(Proyecto proyecto);
    Task<IReadOnlyList<Proyecto>> ListarAsync(CancellationToken ct = default);
    Task<Proyecto?> BuscarAsync(string clave, CancellationToken ct = default);
    Task<Proyecto?> BuscarPorEntornoAsync(Guid entornoId, CancellationToken ct = default);

    /// <summary>Sin seguimiento: tal como están ahora en la base de datos.</summary>
    Task<IReadOnlyList<EntornoProtegido>> ProtegidosAsync(CancellationToken ct = default);
}

public interface IConfiguracionRepository
{
    void Agregar(Configuracion configuracion);
    void AgregarVersion(VersionConfiguracion version);
    Task<IReadOnlyList<(Guid EntornoId, int Numero)>> TodasLasVersionesAsync(CancellationToken ct = default);

    /// <summary>Con seguimiento: los cambios se guardan.</summary>
    Task<VersionConfiguracion?> ObtenerVersionParaCambiarAsync(Guid entornoId, int numero, CancellationToken ct = default);

    /// <summary>Las lee en una sola consulta, para que base y entorno sean del mismo momento.</summary>
    Task<IReadOnlyList<Configuracion>> ObtenerAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default);

    /// <summary>Solo los números de versión, sin leer los valores.</summary>
    Task<IReadOnlyDictionary<Guid, int>> VersionesVigentesAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default);
    Task<VersionConfiguracion?> ObtenerVersionAsync(Guid entornoId, int numero, CancellationToken ct = default);

    /// <summary>De la más reciente a la más antigua, empezando por debajo de <paramref name="anterioresA"/>.</summary>
    Task<IReadOnlyList<ResumenVersion>> HistorialAsync(Guid entornoId, int? anterioresA, int maximo, CancellationToken ct = default);
}

public sealed record ResumenVersion(int Numero, string Autor, string? Comentario, DateTime Fecha);

/// <summary>Lo que tiene que seguir igual para abrir una sesión con lo que se ha comprobado.</summary>
public sealed record EstadoCuenta(bool Activo, string PasswordHash);

public interface IUsuarioRepository
{
    void Agregar(Usuario usuario);
    Task<Usuario?> ObtenerAsync(Guid id, CancellationToken ct = default);

    /// <summary>Sin seguimiento: tal como está ahora en la base de datos.</summary>
    Task<EstadoCuenta?> EstadoVigenteAsync(Guid id, CancellationToken ct = default);
    Task<Usuario?> BuscarPorNombreAsync(string nombre, CancellationToken ct = default);
    Task<Usuario?> BuscarPorSsoAsync(string ssoId, CancellationToken ct = default);

    /// <summary>Sin seguimiento: tal como están ahora en la base de datos.</summary>
    Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct = default);
    Task<bool> HayAdministradorAsync(CancellationToken ct = default);
}

public interface IApiKeyRepository
{
    void Agregar(ApiKey key);
    Task<ApiKey?> ObtenerAsync(Guid id, CancellationToken ct = default);
    Task<ApiKey?> BuscarPorHashAsync(string hash, CancellationToken ct = default);
    Task<IReadOnlyList<ApiKey>> ListarAsync(Guid entornoId, CancellationToken ct = default);

    /// <summary>Vigentes que caducan antes de esa fecha, en cualquier entorno.</summary>
    Task<IReadOnlyList<ApiKey>> ProximasACaducarAsync(DateTime ahoraUtc, DateTime hasta, CancellationToken ct = default);

    /// <summary>Al momento.</summary>
    Task RegistrarUsoAsync(Guid id, DateTime ahoraUtc, CancellationToken ct = default);
}

public interface ISesionRepository
{
    void Agregar(Sesion sesion);
    Task<Sesion?> BuscarPorHashAsync(string hash, CancellationToken ct = default);
    void Cerrar(string hash);
    void CerrarTodas(Guid usuarioId);

    /// <summary>Al momento.</summary>
    Task BorrarCaducadasAsync(DateTime ahoraUtc, CancellationToken ct = default);
}

public interface IAuditoriaRepository
{
    void Agregar(RegistroAuditoria registro);
    Task<IReadOnlyList<RegistroAuditoria>> ListarAsync(long? anterioresA, int maximo, CancellationToken ct = default);
}

public interface IReglasRepository
{
    void Agregar(ReglasProyecto reglas);
    Task<ReglasProyecto?> ObtenerAsync(Guid proyectoId, CancellationToken ct = default);

    /// <summary>Solo el número de versión, tal como está ahora en la base de datos. 0 si nunca ha habido reglas.</summary>
    Task<int> VersionVigenteAsync(Guid proyectoId, CancellationToken ct = default);
}

public interface IPropuestaRepository
{
    void Agregar(Propuesta propuesta);
    Task<Propuesta?> ObtenerAsync(Guid id, CancellationToken ct = default);

    /// <summary>De la más reciente a la más antigua.</summary>
    Task<IReadOnlyList<Propuesta>> ListarAsync(
        IReadOnlyCollection<Guid> entornos,
        bool soloPendientes,
        int maximo,
        CancellationToken ct = default
    );
    Task<IReadOnlyList<Guid>> TodasAsync(CancellationToken ct = default);
}

public interface IAccesoRepository
{
    Task<IntentosAcceso?> IntentosAsync(Guid usuarioId, string origen, CancellationToken ct = default);
    void Agregar(IntentosAcceso intentos);
    void OlvidarIntentos(Guid usuarioId, IReadOnlyCollection<string> origenes);
    Task<Dispositivo?> DispositivoAsync(string hash, CancellationToken ct = default);
    void Agregar(Dispositivo dispositivo);
    void OlvidarDispositivos(Guid usuarioId);

    /// <summary>Al momento.</summary>
    Task BorrarCaducadosAsync(DateTime ahoraUtc, CancellationToken ct = default);
}

public interface ILecturaRepository
{
    /// <summary>Al momento. Si ya consta la misma entrega, suma una vez.</summary>
    Task RegistrarAsync(Lectura lectura, CancellationToken ct = default);
    Task<IReadOnlyList<Lectura>> ListarAsync(string ambito, int maximo, CancellationToken ct = default);

    /// <summary>Al momento.</summary>
    Task BorrarAnterioresAsync(DateTime fecha, CancellationToken ct = default);
}

/// <summary>De dónde llega lo que se está haciendo.</summary>
public interface IOrigenPeticion
{
    string? Ip { get; }
}
