using AppConfig.Domain;
using AppConfig.Domain.Puertos;
using AppConfig.MySql.Context;
using Microsoft.EntityFrameworkCore;

namespace AppConfig.MySql.Repositories;

public class ProyectoRepository(AppConfigDbContext db) : IProyectoRepository
{
    public void Agregar(Proyecto proyecto) => db.Proyectos.Add(proyecto);

    public void Borrar(Proyecto proyecto) => db.Proyectos.Remove(proyecto);

    public async Task<IReadOnlyList<Proyecto>> ListarAsync(CancellationToken ct = default) =>
        await db.Proyectos.OrderBy(p => p.Nombre).ToListAsync(ct);

    public Task<Proyecto?> BuscarAsync(string clave, CancellationToken ct = default) =>
        db.Proyectos.SingleOrDefaultAsync(p => p.Clave == clave, ct);

    public Task<Proyecto?> BuscarPorEntornoAsync(Guid entornoId, CancellationToken ct = default) =>
        db.Proyectos.SingleOrDefaultAsync(p => p.Entornos.Any(e => e.Id == entornoId), ct);

    public async Task<IReadOnlyList<EntornoProtegido>> ProtegidosAsync(CancellationToken ct = default) =>
        await db
            .Proyectos.SelectMany(p => p.Entornos.Where(e => e.Protegido).Select(e => new EntornoProtegido(e.Id, p.Clave, e.Nombre)))
            .ToListAsync(ct);
}

public class ConfiguracionRepository(AppConfigDbContext db) : IConfiguracionRepository
{
    public void Agregar(Configuracion configuracion) => db.Configuraciones.Add(configuracion);

    public void AgregarVersion(VersionConfiguracion version) => db.Versiones.Add(version);

    public async Task<IReadOnlyList<(Guid EntornoId, int Numero)>> TodasLasVersionesAsync(CancellationToken ct = default) =>
        (await db.Versiones.Select(v => new { v.EntornoId, v.Numero }).ToListAsync(ct)).Select(v => (v.EntornoId, v.Numero)).ToList();

    public Task<VersionConfiguracion?> ObtenerVersionParaCambiarAsync(Guid entornoId, int numero, CancellationToken ct = default) =>
        db.Versiones.SingleOrDefaultAsync(v => v.EntornoId == entornoId && v.Numero == numero, ct);

    public async Task<IReadOnlyList<Configuracion>> ObtenerAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default) =>
        await db.Configuraciones.Where(c => entornos.Contains(c.EntornoId)).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, int>> VersionesVigentesAsync(
        IReadOnlyCollection<Guid> entornos,
        CancellationToken ct = default
    ) =>
        await db
            .Configuraciones.Where(c => entornos.Contains(c.EntornoId))
            .Select(c => new { c.EntornoId, c.Version })
            .ToDictionaryAsync(c => c.EntornoId, c => c.Version, ct);

    public Task<VersionConfiguracion?> ObtenerVersionAsync(Guid entornoId, int numero, CancellationToken ct = default) =>
        db.Versiones.AsNoTracking().SingleOrDefaultAsync(v => v.EntornoId == entornoId && v.Numero == numero, ct);

    public async Task<IReadOnlyList<ResumenVersion>> HistorialAsync(
        Guid entornoId,
        int? anterioresA,
        int maximo,
        CancellationToken ct = default
    ) =>
        await db
            .Versiones.Where(v => v.EntornoId == entornoId && (anterioresA == null || v.Numero < anterioresA))
            .OrderByDescending(v => v.Numero)
            .Take(maximo)
            .Select(v => new ResumenVersion(v.Numero, v.Autor, v.Comentario, v.Fecha))
            .ToListAsync(ct);
}

public class UsuarioRepository(AppConfigDbContext db) : IUsuarioRepository
{
    public void Agregar(Usuario usuario) => db.Usuarios.Add(usuario);

    public Task<Usuario?> ObtenerAsync(Guid id, CancellationToken ct = default) => db.Usuarios.SingleOrDefaultAsync(u => u.Id == id, ct);

    public Task<EstadoCuenta?> EstadoVigenteAsync(Guid id, CancellationToken ct = default) =>
        db.Usuarios.Where(u => u.Id == id).Select(u => new EstadoCuenta(u.Activo, u.PasswordHash)).SingleOrDefaultAsync(ct);

    public Task<Usuario?> BuscarPorNombreAsync(string nombre, CancellationToken ct = default) =>
        db.Usuarios.SingleOrDefaultAsync(u => u.Nombre == nombre, ct);

    public Task<Usuario?> BuscarPorSsoAsync(string ssoId, CancellationToken ct = default) =>
        db.Usuarios.SingleOrDefaultAsync(u => u.SsoId == ssoId, ct);

    public async Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct = default) =>
        await db.Usuarios.AsNoTracking().OrderBy(u => u.Nombre).ToListAsync(ct);

    public Task<bool> HayAdministradorAsync(CancellationToken ct = default) => db.Usuarios.AnyAsync(u => u.EsAdmin && u.Activo, ct);
}

public class ApiKeyRepository(AppConfigDbContext db) : IApiKeyRepository
{
    public void Agregar(ApiKey key) => db.ApiKeys.Add(key);

    public Task<ApiKey?> ObtenerAsync(Guid id, CancellationToken ct = default) => db.ApiKeys.SingleOrDefaultAsync(k => k.Id == id, ct);

    public Task<ApiKey?> BuscarPorHashAsync(string hash, CancellationToken ct = default) =>
        db.ApiKeys.AsNoTracking().SingleOrDefaultAsync(k => k.Hash == hash, ct);

    public async Task<IReadOnlyList<ApiKey>> ListarAsync(Guid entornoId, CancellationToken ct = default) =>
        await db.ApiKeys.AsNoTracking().Where(k => k.EntornoId == entornoId).OrderByDescending(k => k.FechaCreado).ToListAsync(ct);

    public async Task<IReadOnlyList<ApiKey>> ProximasACaducarAsync(DateTime ahoraUtc, DateTime hasta, CancellationToken ct = default) =>
        await db
            .ApiKeys.AsNoTracking()
            .Where(k => k.RevocadaEn == null && k.Expira > ahoraUtc && k.Expira <= hasta)
            .OrderBy(k => k.Expira)
            .ToListAsync(ct);

    public Task RegistrarUsoAsync(Guid id, DateTime ahoraUtc, CancellationToken ct = default) =>
        db.ApiKeys.Where(k => k.Id == id).ExecuteUpdateAsync(s => s.SetProperty(k => k.UltimoUso, ahoraUtc), ct);
}

public class SesionRepository(AppConfigDbContext db) : ISesionRepository
{
    public void Agregar(Sesion sesion) => db.Sesiones.Add(sesion);

    public Task<Sesion?> BuscarPorHashAsync(string hash, CancellationToken ct = default) =>
        db.Sesiones.AsNoTracking().SingleOrDefaultAsync(s => s.Hash == hash, ct);

    public void Cerrar(string hash) => db.AlGuardar(ct => db.Sesiones.Where(s => s.Hash == hash).ExecuteDeleteAsync(ct));

    public void CerrarTodas(Guid usuarioId) => db.AlGuardar(ct => db.Sesiones.Where(s => s.UsuarioId == usuarioId).ExecuteDeleteAsync(ct));

    public Task BorrarCaducadasAsync(DateTime ahoraUtc, CancellationToken ct = default) =>
        db.Sesiones.Where(s => s.Expira <= ahoraUtc).ExecuteDeleteAsync(ct);
}

public class AuditoriaRepository(AppConfigDbContext db, IOrigenPeticion origen) : IAuditoriaRepository
{
    public void Agregar(RegistroAuditoria registro) => db.Auditoria.Add(registro.Desde(origen.Ip));

    public async Task<IReadOnlyList<RegistroAuditoria>> ListarAsync(long? anterioresA, int maximo, CancellationToken ct = default) =>
        await db
            .Auditoria.AsNoTracking()
            .Where(r => anterioresA == null || r.Id < anterioresA)
            .OrderByDescending(r => r.Id)
            .Take(maximo)
            .ToListAsync(ct);
}

public class ReglasRepository(AppConfigDbContext db) : IReglasRepository
{
    public void Agregar(ReglasProyecto reglas) => db.Reglas.Add(reglas);

    public Task<ReglasProyecto?> ObtenerAsync(Guid proyectoId, CancellationToken ct = default) =>
        db.Reglas.SingleOrDefaultAsync(r => r.ProyectoId == proyectoId, ct);

    public Task<int> VersionVigenteAsync(Guid proyectoId, CancellationToken ct = default) =>
        db.Reglas.Where(r => r.ProyectoId == proyectoId).Select(r => r.Version).SingleOrDefaultAsync(ct);
}

public class PropuestaRepository(AppConfigDbContext db) : IPropuestaRepository
{
    public void Agregar(Propuesta propuesta) => db.Propuestas.Add(propuesta);

    public Task<Propuesta?> ObtenerAsync(Guid id, CancellationToken ct = default) =>
        db.Propuestas.SingleOrDefaultAsync(p => p.Id == id, ct);

    public async Task<IReadOnlyList<Propuesta>> ListarAsync(
        IReadOnlyCollection<Guid> entornos,
        bool soloPendientes,
        int maximo,
        CancellationToken ct = default
    ) =>
        await db
            .Propuestas.AsNoTracking()
            .Where(p => entornos.Contains(p.EntornoId) && (!soloPendientes || p.Estado == EstadoPropuesta.Pendiente))
            .OrderByDescending(p => p.Estado == EstadoPropuesta.Pendiente)
            .ThenByDescending(p => p.Fecha)
            .Take(maximo)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> TodasAsync(CancellationToken ct = default) =>
        await db.Propuestas.Select(p => p.Id).ToListAsync(ct);
}

public class AccesoRepository(AppConfigDbContext db) : IAccesoRepository
{
    public Task<IntentosAcceso?> IntentosAsync(Guid usuarioId, string origen, CancellationToken ct = default) =>
        db.Intentos.SingleOrDefaultAsync(i => i.UsuarioId == usuarioId && i.Origen == origen, ct);

    public void Agregar(IntentosAcceso intentos) => db.Intentos.Add(intentos);

    /// <summary>También deja de seguirlos, para que no se vuelvan a guardar.</summary>
    public void OlvidarIntentos(Guid usuarioId, IReadOnlyCollection<string> origenes)
    {
        foreach (var seguido in db.ChangeTracker.Entries<IntentosAcceso>().ToList())
            seguido.State = EntityState.Detached;
        db.AlGuardar(ct => db.Intentos.Where(i => i.UsuarioId == usuarioId && origenes.Contains(i.Origen)).ExecuteDeleteAsync(ct));
    }

    public Task<Dispositivo?> DispositivoAsync(string hash, CancellationToken ct = default) =>
        db.Dispositivos.AsNoTracking().SingleOrDefaultAsync(d => d.Hash == hash, ct);

    public void Agregar(Dispositivo dispositivo) => db.Dispositivos.Add(dispositivo);

    public void OlvidarDispositivos(Guid usuarioId) =>
        db.AlGuardar(ct => db.Dispositivos.Where(d => d.UsuarioId == usuarioId).ExecuteDeleteAsync(ct));

    public async Task BorrarCaducadosAsync(DateTime ahoraUtc, CancellationToken ct = default)
    {
        await db.Dispositivos.Where(d => d.Expira <= ahoraUtc).ExecuteDeleteAsync(ct);
        await db.Intentos.Where(i => i.Caduca <= ahoraUtc).ExecuteDeleteAsync(ct);
    }
}

public class LecturaRepository(AppConfigDbContext db) : ILecturaRepository
{
    public Task RegistrarAsync(Lectura l, CancellationToken ct = default) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO lecturas (ApiKeyId, VersionBase, Version, Ip, Nombre, Ambito, Primera, Ultima, Veces)
            VALUES ({l.ApiKeyId}, {l.VersionBase}, {l.Version}, {l.Ip}, {l.Nombre}, {l.Ambito}, {l.Primera}, {l.Ultima}, 1)
            ON DUPLICATE KEY UPDATE Veces = Veces + 1, Ultima = VALUES(Ultima)
            """,
            ct
        );

    public async Task<IReadOnlyList<Lectura>> ListarAsync(string ambito, int maximo, CancellationToken ct = default) =>
        await db.Lecturas.AsNoTracking().Where(l => l.Ambito == ambito).OrderByDescending(l => l.Ultima).Take(maximo).ToListAsync(ct);

    public Task BorrarAnterioresAsync(DateTime fecha, CancellationToken ct = default) =>
        db.Lecturas.Where(l => l.Ultima < fecha).ExecuteDeleteAsync(ct);
}
