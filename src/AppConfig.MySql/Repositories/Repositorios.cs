using AppConfig.Domain;
using AppConfig.Domain.Puertos;
using AppConfig.MySql.Context;
using Microsoft.EntityFrameworkCore;

namespace AppConfig.MySql.Repositories;

public class ProyectoRepository(AppConfigDbContext db) : IProyectoRepository
{
    public void Agregar(Proyecto proyecto) => db.Proyectos.Add(proyecto);
    public void Borrar(Proyecto proyecto) => db.Proyectos.Remove(proyecto);
    public async Task<IReadOnlyList<Proyecto>> ListarAsync(CancellationToken ct = default) => await db.Proyectos.OrderBy(p => p.Nombre).ToListAsync(ct);
    public Task<Proyecto?> BuscarAsync(string clave, CancellationToken ct = default) => db.Proyectos.SingleOrDefaultAsync(p => p.Clave == clave, ct);
    public Task<Proyecto?> BuscarPorEntornoAsync(Guid entornoId, CancellationToken ct = default) =>
        db.Proyectos.SingleOrDefaultAsync(p => p.Entornos.Any(e => e.Id == entornoId), ct);
}

public class ConfiguracionRepository(AppConfigDbContext db) : IConfiguracionRepository
{
    public void Agregar(Configuracion configuracion) => db.Configuraciones.Add(configuracion);
    public void AgregarVersion(VersionConfiguracion version) => db.Versiones.Add(version);

    public async Task<IReadOnlyList<Configuracion>> ObtenerAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default) =>
        await db.Configuraciones.Where(c => entornos.Contains(c.EntornoId)).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, int>> VersionesVigentesAsync(IReadOnlyCollection<Guid> entornos, CancellationToken ct = default) =>
        await db.Configuraciones.Where(c => entornos.Contains(c.EntornoId)).Select(c => new { c.EntornoId, c.Version }).ToDictionaryAsync(c => c.EntornoId, c => c.Version, ct);

    public Task<VersionConfiguracion?> ObtenerVersionAsync(Guid entornoId, int numero, CancellationToken ct = default) =>
        db.Versiones.AsNoTracking().SingleOrDefaultAsync(v => v.EntornoId == entornoId && v.Numero == numero, ct);

    public async Task<IReadOnlyList<ResumenVersion>> HistorialAsync(Guid entornoId, int? anterioresA, int maximo, CancellationToken ct = default) =>
        await db.Versiones.Where(v => v.EntornoId == entornoId && (anterioresA == null || v.Numero < anterioresA)).OrderByDescending(v => v.Numero).Take(maximo)
            .Select(v => new ResumenVersion(v.Numero, v.Autor, v.Comentario, v.Fecha)).ToListAsync(ct);
}

public class UsuarioRepository(AppConfigDbContext db) : IUsuarioRepository
{
    public void Agregar(Usuario usuario) => db.Usuarios.Add(usuario);
    public Task<Usuario?> ObtenerAsync(Guid id, CancellationToken ct = default) => db.Usuarios.SingleOrDefaultAsync(u => u.Id == id, ct);
    public Task<Usuario?> BuscarPorNombreAsync(string nombre, CancellationToken ct = default) => db.Usuarios.SingleOrDefaultAsync(u => u.Nombre == nombre, ct);
    public async Task<IReadOnlyList<Usuario>> ListarAsync(CancellationToken ct = default) => await db.Usuarios.AsNoTracking().OrderBy(u => u.Nombre).ToListAsync(ct);
    public Task<bool> HayAdministradorAsync(CancellationToken ct = default) => db.Usuarios.AnyAsync(u => u.EsAdmin && u.Activo, ct);
}

public class ApiKeyRepository(AppConfigDbContext db) : IApiKeyRepository
{
    public void Agregar(ApiKey key) => db.ApiKeys.Add(key);
    public Task<ApiKey?> ObtenerAsync(Guid id, CancellationToken ct = default) => db.ApiKeys.SingleOrDefaultAsync(k => k.Id == id, ct);
    public Task<ApiKey?> BuscarPorHashAsync(string hash, CancellationToken ct = default) => db.ApiKeys.AsNoTracking().SingleOrDefaultAsync(k => k.Hash == hash, ct);
    public async Task<IReadOnlyList<ApiKey>> ListarAsync(Guid entornoId, CancellationToken ct = default) =>
        await db.ApiKeys.AsNoTracking().Where(k => k.EntornoId == entornoId).OrderByDescending(k => k.FechaCreado).ToListAsync(ct);
    public Task RegistrarUsoAsync(Guid id, DateTime ahoraUtc, CancellationToken ct = default) =>
        db.ApiKeys.Where(k => k.Id == id).ExecuteUpdateAsync(s => s.SetProperty(k => k.UltimoUso, ahoraUtc), ct);
}

public class SesionRepository(AppConfigDbContext db) : ISesionRepository
{
    public void Agregar(Sesion sesion) => db.Sesiones.Add(sesion);
    public Task<Sesion?> BuscarPorHashAsync(string hash, CancellationToken ct = default) => db.Sesiones.AsNoTracking().SingleOrDefaultAsync(s => s.Hash == hash, ct);
    public Task CerrarAsync(string hash, CancellationToken ct = default) => db.Sesiones.Where(s => s.Hash == hash).ExecuteDeleteAsync(ct);
    public Task CerrarTodasAsync(Guid usuarioId, CancellationToken ct = default) => db.Sesiones.Where(s => s.UsuarioId == usuarioId).ExecuteDeleteAsync(ct);
    public Task BorrarCaducadasAsync(DateTime ahoraUtc, CancellationToken ct = default) => db.Sesiones.Where(s => s.Expira <= ahoraUtc).ExecuteDeleteAsync(ct);
}

public class AuditoriaRepository(AppConfigDbContext db) : IAuditoriaRepository
{
    public void Agregar(RegistroAuditoria registro) => db.Auditoria.Add(registro);
    public async Task<IReadOnlyList<RegistroAuditoria>> ListarAsync(long? anterioresA, int maximo, CancellationToken ct = default) =>
        await db.Auditoria.AsNoTracking().Where(r => anterioresA == null || r.Id < anterioresA).OrderByDescending(r => r.Id).Take(maximo).ToListAsync(ct);
}
