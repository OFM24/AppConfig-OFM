using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public class Sesiones(IUsuarioRepository usuarios, ISesionRepository sesiones, IAuditoriaRepository auditoria, IHasherPassword hasher, IUnidadTrabajo trabajo, TimeProvider reloj)
{
    private static string? _hashFicticio;

    /// <summary>Devuelve el valor de la sesión, o null si no puede entrar. No dice por qué, para no revelar qué cuentas existen.</summary>
    public async Task<(string Valor, Usuario Usuario)?> IniciarAsync(string? nombre, string? password, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora();
        var usuario = await usuarios.BuscarPorNombreAsync((nombre ?? "").Trim(), ct);
        password = password?.Length <= Usuario.PasswordMaximo ? password : "";
        // Sin usuario se comprueba igualmente un hash, para tardar lo mismo.
        var correcta = hasher.Verificar(usuario?.PasswordHash ?? (_hashFicticio ??= hasher.Hash(Credenciales.Generar(""))), password);
        if (usuario is null || !usuario.PuedeEntrar(ahora)) return null;
        if (!correcta)
        {
            usuario.RegistrarFallo(ahora);
            if (usuario.BloqueadoHasta > ahora) auditoria.Agregar(new(usuario.Nombre, "cuenta.bloqueada", null, "Demasiados intentos fallidos", ahora));
            await trabajo.GuardarAsync(ct);
            return null;
        }
        usuario.RegistrarAcceso();
        await sesiones.BorrarCaducadasAsync(ahora, ct);
        var (sesion, valor) = Sesion.Abrir(usuario.Id, ahora);
        sesiones.Agregar(sesion);
        auditoria.Agregar(new(usuario.Nombre, "sesion.iniciada", null, null, ahora));
        await trabajo.GuardarAsync(ct);
        return (valor, usuario);
    }

    public async Task<Usuario?> ValidarAsync(string valor, CancellationToken ct = default) =>
        await sesiones.BuscarPorHashAsync(Credenciales.Hash(valor), ct) is { } sesion && sesion.Expira > reloj.Ahora()
        && await usuarios.ObtenerAsync(sesion.UsuarioId, ct) is { Activo: true } usuario ? usuario : null;

    public Task CerrarAsync(string valor, CancellationToken ct = default) => sesiones.CerrarAsync(Credenciales.Hash(valor), ct);
}
