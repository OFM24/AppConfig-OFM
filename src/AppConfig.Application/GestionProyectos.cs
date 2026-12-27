using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public sealed record EntornoVisible(string Nombre, bool EsBase, Nivel Nivel, bool Protegido);
public sealed record ProyectoVisible(string Clave, string Nombre, IReadOnlyList<EntornoVisible> Entornos);

public class GestionProyectos(Acceso acceso, IProyectoRepository proyectos, IUsuarioRepository usuarios, IConfiguracionRepository configuraciones, IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo, INotificadorCambios notificador, TimeProvider reloj)
{
    /// <summary>Proyectos en los que el usuario puede ver algún entorno, solo con esos entornos.</summary>
    public async Task<IReadOnlyList<ProyectoVisible>> ListarAsync(Guid actor, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        return (await proyectos.ListarAsync(ct)).Select(p => Ver(p, usuario)).Where(p => p.Entornos.Count > 0).ToList();
    }

    public async Task<ProyectoVisible> CrearAsync(Guid actor, string clave, string nombre, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        var proyecto = new Proyecto(clave, nombre, reloj.Ahora());
        if (await proyectos.BuscarAsync(proyecto.Clave, ct) is not null) throw new ConflictoException($"El proyecto '{proyecto.Clave}' ya existe.");
        proyectos.Agregar(proyecto);
        foreach (var entorno in proyecto.Entornos) configuraciones.Agregar(new Configuracion(entorno.Id));
        auditoria.Agregar(new(admin.Nombre, "proyecto.creado", proyecto.Clave, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return Ver(proyecto, admin);
    }

    public async Task<ProyectoVisible> AgregarEntornoAsync(Guid actor, string clave, string nombre, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        var proyecto = await acceso.ProyectoAsync(clave, ct);
        var entorno = proyecto.AgregarEntorno(nombre);
        configuraciones.Agregar(new Configuracion(entorno.Id));
        auditoria.Agregar(new(admin.Nombre, "entorno.creado", $"{proyecto.Clave}/{entorno.Nombre}", null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return Ver(proyecto, admin);
    }

    /// <summary>Exige, o deja de exigir, que otra persona apruebe los cambios de un entorno.</summary>
    public async Task<ProyectoVisible> ProtegerAsync(Guid actor, string clave, string nombre, bool proteger, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        var proyecto = await acceso.ProyectoAsync(clave, ct);
        var entorno = proyecto.BuscarEntorno(nombre) ?? throw new NoEncontradoException("El entorno no existe.");
        var protegidos = proyecto.Entornos.Where(e => e.Protegido).ToList();
        proyecto.Proteger(entorno, proteger);
        var nuevos = proyecto.Entornos.Where(e => e.Protegido).Except(protegidos).ToList();
        var activos = (await usuarios.ListarAsync(ct)).Where(u => u.Activo).ToList();
        if (nuevos.FirstOrDefault(e => activos.Count(u => u.NivelEn(e.Id) == Nivel.Editor) < 2) is { } solo)
            throw new DominioException($"Hacen falta al menos dos personas que puedan editar '{solo.Nombre}': una propone y otra aprueba.");
        foreach (var e in proteger ? nuevos : protegidos.Where(e => !e.Protegido))
            auditoria.Agregar(new(admin.Nombre, proteger ? "entorno.protegido" : "entorno.desprotegido", $"{proyecto.Clave}/{e.Nombre}", null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return Ver(proyecto, admin);
    }

    /// <summary>Borra también sus valores, historial y API keys. No se puede deshacer, así que hay que repetir la clave.</summary>
    public async Task BorrarAsync(Guid actor, string clave, string? confirmacion, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        var proyecto = await acceso.ProyectoAsync(clave, ct);
        if (confirmacion != proyecto.Clave) throw new DominioException("Para borrar el proyecto, confirma escribiendo su clave.");
        proyectos.Borrar(proyecto);
        auditoria.Agregar(new(admin.Nombre, "proyecto.borrado", proyecto.Clave, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        notificador.Avisar(proyecto.Id); // Las aplicaciones conectadas descubren que su API key ya no vale.
    }

    private static ProyectoVisible Ver(Proyecto proyecto, Usuario usuario) => new(proyecto.Clave, proyecto.Nombre,
        proyecto.Entornos.OrderBy(e => e.Orden).Where(e => usuario.NivelEn(e.Id) is not null)
            .Select(e => new EntornoVisible(e.Nombre, e.EsBase, usuario.NivelEn(e.Id)!.Value, e.Protegido)).ToList());
}
