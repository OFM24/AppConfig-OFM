using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <param name="Pendiente">Falta el código del segundo factor: <paramref name="Valor"/> solo sirve para enviarlo.</param>
/// <param name="Dispositivo">Valor nuevo que debe recordar el navegador, si aún no era conocido.</param>
public sealed record AccesoConcedido(string Valor, Usuario Usuario, bool Pendiente, string? Dispositivo);

public class Sesiones(
    IUsuarioRepository usuarios,
    ISesionRepository sesiones,
    IAccesoRepository accesos,
    IAuditoriaRepository auditoria,
    IHasherPassword hasher,
    SegundoFactor segundoFactor,
    IOrigenPeticion origen,
    IUnidadTrabajo trabajo,
    TimeProvider reloj
)
{
    private static string? _hashFicticio;

    /// <summary>Devuelve null si no puede entrar. No dice por qué, para no revelar qué cuentas existen.</summary>
    /// <param name="dispositivo">El que se entregó a ese navegador la última vez que entró, si lo hay.</param>
    public async Task<AccesoConcedido?> IniciarAsync(string? nombre, string? password, string? dispositivo, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora();
        var usuario = await usuarios.BuscarPorNombreAsync((nombre ?? "").Trim(), ct);
        password = password?.Length <= Usuario.PasswordMaximo ? password : "";
        // Sin usuario se comprueba igualmente un hash, para tardar lo mismo.
        _hashFicticio ??= hasher.Hash(Credenciales.Generar(""));
        var correcta = hasher.Verificar(usuario is { PasswordHash.Length: > 0 } ? usuario.PasswordHash : _hashFicticio, password);
        if (usuario is null)
        {
            // Sin el nombre: es fácil escribir ahí la contraseña por error.
            await FalloAsync("desconocido", "La cuenta no existe", ct);
            return null;
        }

        var conocido = await ConocidoAsync(usuario, dispositivo, ct);
        string[] origenes = conocido is null ? ["ip:" + origen.Ip, IntentosAcceso.Conjunto] : ["nav:" + conocido.Hash];
        var intentos = new List<IntentosAcceso>();
        foreach (var o in origenes)
            intentos.Add(await IntentosAsync(usuario, o, ct));
        if (intentos.Any(i => i.Bloqueado(ahora)))
        {
            await FalloAsync(usuario.Nombre, "Bloqueado por fallos anteriores", ct);
            return null;
        }
        if (!correcta || !usuario.Activo)
        {
            var bloqueados = intentos.Where(i => i.Fallar(ahora)).ToList();
            if (bloqueados.Count > 0)
            {
                var motivo = bloqueados.Any(b => b.Origen == IntentosAcceso.Conjunto)
                    ? "Todos los navegadores desconocidos, por demasiados fallos"
                    : "Demasiados fallos desde el mismo sitio";
                auditoria.Agregar(new(usuario.Nombre, "acceso.bloqueado", null, motivo, ahora));
            }
            await FalloAsync(usuario.Nombre, usuario.Activo ? "Contraseña incorrecta" : "Cuenta desactivada", ct);
            return null;
        }
        accesos.OlvidarIntentos(usuario.Id, [origenes[0]]);
        var passwordVerificada = usuario.PasswordHash;
        return await ConcederAsync(usuario, conocido is not null, "sesion.iniciada", SigueIgualAsync, ct);

        async Task<bool> SigueIgualAsync() =>
            await usuarios.EstadoVigenteAsync(usuario.Id, ct) is { Activo: true } estado && estado.PasswordHash == passwordVerificada;
    }

    /// <summary>Entra con la identidad que ha confirmado el SSO. Si la cuenta tiene segundo factor, se pide también.</summary>
    /// <param name="crear">Crear la cuenta si no existe. Nace sin ningún permiso.</param>
    public async Task<AccesoConcedido> IniciarSsoAsync(
        string ssoId,
        string? nombre,
        bool crear,
        string? dispositivo,
        CancellationToken ct = default
    )
    {
        var usuario = await usuarios.BuscarPorSsoAsync(ssoId, ct);
        var esNuevo = usuario is null;
        if (usuario is null)
        {
            // No se vincula por el nombre: quien se registre en el SSO como "admin" se quedaría con la cuenta de aquí.
            if (!crear)
                throw new AccesoDenegadoException(
                    "Tu usuario del SSO no está vinculado a ninguna cuenta. Entra con tu contraseña y vincúlalo en Mi cuenta."
                );
            usuario = new Usuario(await NombreLibreAsync(nombre, ct), "", false, reloj.Ahora());
            usuario.VincularSso(ssoId);
            usuarios.Agregar(usuario);
            auditoria.Agregar(new("sso", "usuario.creado", null, usuario.Nombre, reloj.Ahora()));
        }
        if (!usuario.Activo)
            throw new AccesoDenegadoException("La cuenta está desactivada.");
        var conocido = await ConocidoAsync(usuario, dispositivo, ct) is not null;
        return await ConcederAsync(usuario, conocido, "sesion.iniciada-sso", SigueActivaAsync, ct)
            ?? throw new AccesoDenegadoException("La cuenta está desactivada.");

        // Aquí la contraseña no cuenta. Y una cuenta que se crea ahora todavía no está en la base de datos.
        async Task<bool> SigueActivaAsync() => esNuevo || await usuarios.EstadoVigenteAsync(usuario.Id, ct) is { Activo: true };
    }

    /// <summary>Segundo paso: un código de la aplicación o uno de recuperación. Null si no es válido.</summary>
    public async Task<AccesoConcedido?> ConfirmarAsync(
        string pendiente,
        string? codigo,
        string? dispositivo,
        CancellationToken ct = default
    )
    {
        if (
            await sesiones.BuscarPorHashAsync(Sesion.HashPendiente(pendiente), ct) is not { } sesion
            || sesion.Expira <= reloj.Ahora()
            || await usuarios.ObtenerAsync(sesion.UsuarioId, ct) is not { Activo: true } usuario
        )
            return null;
        if (!await segundoFactor.ComprobarAsync(usuario, codigo, ct))
            return null;
        sesiones.Cerrar(sesion.Hash);
        var conocido = await ConocidoAsync(usuario, dispositivo, ct) is not null;
        return await AbrirAsync(usuario, conocido, "sesion.iniciada", SiguePendienteAsync, ct);

        // Cambiar la contraseña, desactivar la cuenta o restablecer el segundo factor cierra también las pendientes.
        async Task<bool> SiguePendienteAsync() => await sesiones.BuscarPorHashAsync(sesion.Hash, ct) is not null;
    }

    public async Task<Usuario?> ValidarAsync(string valor, CancellationToken ct = default)
    {
        if (await sesiones.BuscarPorHashAsync(Credenciales.Hash(valor), ct) is not { } sesion || sesion.Expira <= reloj.Ahora())
            return null;
        return await usuarios.ObtenerAsync(sesion.UsuarioId, ct) is { Activo: true } usuario ? usuario : null;
    }

    public async Task CerrarAsync(string valor, CancellationToken ct = default)
    {
        sesiones.Cerrar(Credenciales.Hash(valor));
        await trabajo.GuardarAsync(ct);
    }

    /// <param name="sigueValiendo">Lo que permitía entrar, comprobado otra vez al guardar.</param>
    /// <returns>Null si ha dejado de valer mientras tanto.</returns>
    private async Task<AccesoConcedido?> ConcederAsync(
        Usuario usuario,
        bool conocido,
        string accion,
        Func<Task<bool>> sigueValiendo,
        CancellationToken ct
    )
    {
        if (!usuario.TieneSegundoFactor)
            return await AbrirAsync(usuario, conocido, accion, sigueValiendo, ct);
        var (sesion, valor) = Sesion.AbrirPendiente(usuario.Id, reloj.Ahora());
        sesiones.Agregar(sesion);
        return await GuardarSiSigueAsync(usuario, sigueValiendo, ct) ? new(valor, usuario, true, null) : null;
    }

    /// <inheritdoc cref="ConcederAsync"/>
    private async Task<AccesoConcedido?> AbrirAsync(
        Usuario usuario,
        bool conocido,
        string accion,
        Func<Task<bool>> sigueValiendo,
        CancellationToken ct
    )
    {
        var ahora = reloj.Ahora();
        await sesiones.BorrarCaducadasAsync(ahora, ct);
        var (sesion, valor) = Sesion.Abrir(usuario.Id, ahora);
        sesiones.Agregar(sesion);
        string? recordar = null;
        if (!conocido)
        {
            (var nuevo, recordar) = Dispositivo.Recordar(usuario.Id, ahora);
            accesos.Agregar(nuevo);
        }
        auditoria.Agregar(new(usuario.Nombre, accion, null, null, ahora));
        return await GuardarSiSigueAsync(usuario, sigueValiendo, ct) ? new(valor, usuario, false, recordar) : null;
    }

    /// <summary>
    /// Quien cambia la contraseña o desactiva la cuenta cierra las sesiones que hay en ese momento. Con la cuenta bloqueada, esta se abre antes, y
    /// la cierra, o después, y aquí se ve el cambio.
    /// </summary>
    private async Task<bool> GuardarSiSigueAsync(Usuario usuario, Func<Task<bool>> sigueValiendo, CancellationToken ct)
    {
        var sigue = false;
        await trabajo.EnExclusivaAsync(
            Cerrojo.Cuenta(usuario.Id),
            async () =>
            {
                sigue = await sigueValiendo();
                if (sigue)
                    await trabajo.GuardarAsync(ct);
            },
            ct
        );
        if (sigue)
            return true;
        trabajo.Olvidar();
        await FalloAsync(usuario.Nombre, "La cuenta ha cambiado mientras entraba", ct);
        return false;
    }

    private async Task<Dispositivo?> ConocidoAsync(Usuario usuario, string? valor, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(valor))
            return null;
        var dispositivo = await accesos.DispositivoAsync(Credenciales.Hash(valor), ct);
        return dispositivo?.UsuarioId == usuario.Id && dispositivo.Expira > reloj.Ahora() ? dispositivo : null;
    }

    private async Task<IntentosAcceso> IntentosAsync(Usuario usuario, string origenIntento, CancellationToken ct)
    {
        if (await accesos.IntentosAsync(usuario.Id, origenIntento, ct) is { } existentes)
            return existentes;
        var nuevos = new IntentosAcceso(usuario.Id, origenIntento);
        accesos.Agregar(nuevos);
        return nuevos;
    }

    private async Task FalloAsync(string autor, string motivo, CancellationToken ct)
    {
        auditoria.Agregar(new(autor, "acceso.fallido", null, motivo, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    private async Task<string> NombreLibreAsync(string? nombre, CancellationToken ct)
    {
        var letras = (nombre ?? "").ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var limpio = string.Join('-', new string(letras).Split('-', StringSplitOptions.RemoveEmptyEntries));
        limpio = limpio.Length == 0 ? "usuario" : limpio[..Math.Min(limpio.Length, 40)].TrimEnd('-');
        var candidato = limpio;
        for (var i = 2; await usuarios.BuscarPorNombreAsync(candidato, ct) is not null; i++)
            candidato = $"{limpio}-{i}";
        return candidato;
    }
}
