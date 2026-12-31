using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public sealed record PermisoVisible(string Proyecto, string Entorno, Nivel Nivel);

public sealed record UsuarioVisible(
    Guid Id,
    string Nombre,
    bool EsAdmin,
    bool Activo,
    bool SegundoFactor,
    bool Sso,
    IReadOnlyList<PermisoVisible> Permisos
);

public class GestionUsuarios(
    Acceso acceso,
    IUsuarioRepository usuarios,
    IProyectoRepository proyectos,
    ISesionRepository sesiones,
    IAccesoRepository accesos,
    IAuditoriaRepository auditoria,
    IHasherPassword hasher,
    IUnidadTrabajo trabajo,
    CambiosDePlantilla plantilla,
    TimeProvider reloj
)
{
    public async Task<IReadOnlyList<UsuarioVisible>> ListarAsync(Guid actor, CancellationToken ct = default)
    {
        await acceso.AdministradorAsync(actor, ct);
        var entornos = (await proyectos.ListarAsync(ct))
            .SelectMany(p => p.Entornos.Select(e => (Proyecto: p.Clave, Entorno: e)))
            .OrderBy(x => x.Proyecto)
            .ThenBy(x => x.Entorno.Orden)
            .ToList();
        return (await usuarios.ListarAsync(ct)).Select(Ver).ToList();

        UsuarioVisible Ver(Usuario u)
        {
            var niveles = u.Permisos.ToDictionary(p => p.EntornoId, p => p.Nivel);
            var permisos = entornos
                .Where(x => niveles.ContainsKey(x.Entorno.Id))
                .Select(x => new PermisoVisible(x.Proyecto, x.Entorno.Nombre, niveles[x.Entorno.Id]))
                .ToList();
            return new(u.Id, u.Nombre, u.EsAdmin, u.Activo, u.TieneSegundoFactor, u.SsoId is not null, permisos);
        }
    }

    public async Task<Guid> CrearAsync(Guid actor, string nombre, string password, bool esAdmin, CancellationToken ct = default) =>
        await CrearAsync((await acceso.AdministradorAsync(actor, ct)).Nombre, nombre, password, esAdmin, ct);

    /// <summary>Para el arranque: crea el administrador inicial si no hay ninguno. Devuelve false si ya lo había.</summary>
    public async Task<bool> PrimerAdministradorAsync(string nombre, string password, CancellationToken ct = default)
    {
        if (await usuarios.HayAdministradorAsync(ct))
            return false;
        await CrearAsync("sistema", nombre, password, true, ct);
        return true;
    }

    public Task<bool> HayAdministradorAsync(CancellationToken ct = default) => usuarios.HayAdministradorAsync(ct);

    public async Task ModificarAsync(Guid actor, Guid id, bool esAdmin, bool activo, string? passwordNueva, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        // Nadie se queda fuera por error. Que quede algún administrador lo comprueba la plantilla al guardar.
        if (actor == id && !(esAdmin && activo))
            throw new DominioException("No puedes desactivarte ni quitarte el rol de administrador.");
        var usuario = await ObtenerAsync(id, ct);
        usuario.CambiarEstado(esAdmin, activo);
        var cambiaPassword = !string.IsNullOrEmpty(passwordNueva);
        if (cambiaPassword)
            CambiarPassword(usuario, passwordNueva!);
        var detalle = $"{usuario.Nombre}: admin={SiNo(esAdmin)}, activo={SiNo(activo)}{(cambiaPassword ? ", contraseña nueva" : "")}";
        auditoria.Agregar(new(admin.Nombre, "usuario.modificado", null, detalle, reloj.Ahora()));
        if (!activo || cambiaPassword)
            CerrarTodo(id);
        await plantilla.GuardarAsync(ct);
    }

    /// <summary>Para quien ha perdido el móvil y los códigos de recuperación.</summary>
    public async Task RestablecerSegundoFactorAsync(Guid actor, Guid id, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        if (actor == id)
            throw new DominioException("Quítalo desde tu cuenta, con un código.");
        var usuario = await ObtenerAsync(id, ct);
        usuario.QuitarSegundoFactor();
        auditoria.Agregar(new(admin.Nombre, "2fa.restablecido", null, usuario.Nombre, reloj.Ahora()));
        CerrarTodo(id);
        await trabajo.GuardarAsync(ct);
    }

    /// <param name="nivel">Null retira el permiso.</param>
    public async Task ConcederAsync(Guid actor, Guid id, string proyecto, string entorno, Nivel? nivel, CancellationToken ct = default)
    {
        var admin = await acceso.AdministradorAsync(actor, ct);
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        var usuario = await ObtenerAsync(id, ct);
        usuario.Conceder(contexto.Entorno.Id, nivel);
        auditoria.Agregar(
            new(admin.Nombre, "permiso.cambiado", contexto.Ambito, $"{usuario.Nombre}: {nivel?.ToString() ?? "sin acceso"}", reloj.Ahora())
        );
        await plantilla.GuardarAsync(ct);
    }

    /// <summary>Cambia la contraseña propia y cierra todas las sesiones, incluida la actual.</summary>
    public async Task CambiarMiPasswordAsync(Guid actor, string actual, string nueva, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        if (usuario.PasswordHash.Length == 0)
            throw new DominioException("Tu cuenta entra por el SSO. Si también quieres una contraseña, pídesela a un administrador.");
        if (actual.Length > Usuario.PasswordMaximo || !hasher.Verificar(usuario.PasswordHash, actual))
            throw new DominioException("La contraseña actual no es correcta.");
        CambiarPassword(usuario, nueva);
        auditoria.Agregar(new(usuario.Nombre, "password.cambiada", null, null, reloj.Ahora()));
        CerrarTodo(actor);
        await trabajo.GuardarAsync(ct);
    }

    /// <summary>Se guarda junto con el cambio que lo exige: si no se pueden cerrar, tampoco se hace el cambio.</summary>
    private void CerrarTodo(Guid id)
    {
        sesiones.CerrarTodas(id);
        accesos.OlvidarDispositivos(id);
    }

    private async Task<Guid> CrearAsync(string autor, string nombre, string password, bool esAdmin, CancellationToken ct)
    {
        Usuario.ValidarPassword(password);
        var usuario = new Usuario(nombre, hasher.Hash(password), esAdmin, reloj.Ahora());
        if (await usuarios.BuscarPorNombreAsync(usuario.Nombre, ct) is not null)
            throw new ConflictoException($"El usuario '{usuario.Nombre}' ya existe.");
        usuarios.Agregar(usuario);
        auditoria.Agregar(new(autor, "usuario.creado", null, usuario.Nombre + (esAdmin ? " (administrador)" : ""), reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return usuario.Id;
    }

    private static string SiNo(bool valor) => valor ? "sí" : "no";

    private void CambiarPassword(Usuario usuario, string nueva)
    {
        Usuario.ValidarPassword(nueva);
        usuario.CambiarPassword(hasher.Hash(nueva));
    }

    private async Task<Usuario> ObtenerAsync(Guid id, CancellationToken ct) =>
        await usuarios.ObtenerAsync(id, ct) ?? throw new NoEncontradoException("El usuario no existe.");
}
