using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Lo que cada persona configura de su propia cuenta: el segundo factor y el vínculo con el SSO.</summary>
public class SegundoFactor(Acceso acceso, IUsuarioRepository usuarios, IAccesoRepository accesos, IAuditoriaRepository auditoria, ICifrador cifrador, IUnidadTrabajo trabajo, TimeProvider reloj)
{
    private const string Clave = "totp";

    /// <summary>Genera el secreto que se da de alta en la aplicación de autenticación. No se exige hasta confirmarlo.</summary>
    public async Task<(string Usuario, string Secreto)> PrepararAsync(Guid actor, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        var secreto = Totp.NuevoSecreto();
        usuario.PrepararSegundoFactor(cifrador.Cifrar(secreto, usuario.Id, Clave));
        await trabajo.GuardarAsync(ct);
        return (usuario.Nombre, secreto);
    }

    /// <summary>Lo activa si el código es correcto y devuelve los de recuperación.</summary>
    public async Task<IReadOnlyList<string>> ActivarAsync(Guid actor, string codigo, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        if (Paso(usuario, codigo) is not { } paso) throw new DominioException("El código no es correcto. Comprueba la hora del móvil.");
        var recuperacion = usuario.ActivarSegundoFactor(paso);
        auditoria.Agregar(new(usuario.Nombre, "2fa.activado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return recuperacion;
    }

    public async Task QuitarAsync(Guid actor, string codigo, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        var intentos = await accesos.IntentosAsync(actor, IntentosAcceso.SegundoFactor, ct);
        if (intentos is null) accesos.Agregar(intentos = new(actor, IntentosAcceso.SegundoFactor));
        if (intentos.Bloqueado(reloj.Ahora()) || !Usar(usuario, codigo))
        {
            intentos.Fallar(reloj.Ahora());
            await trabajo.GuardarAsync(ct);
            throw new DominioException("El código no es correcto.");
        }
        usuario.QuitarSegundoFactor();
        auditoria.Agregar(new(usuario.Nombre, "2fa.quitado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    public async Task VincularSsoAsync(Guid actor, string ssoId, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        if (await usuarios.BuscarPorSsoAsync(ssoId, ct) is { } otro && otro.Id != actor) throw new ConflictoException("Ese usuario del SSO ya está vinculado a otra cuenta.");
        usuario.VincularSso(ssoId);
        auditoria.Agregar(new(usuario.Nombre, "sso.vinculado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    public async Task DesvincularSsoAsync(Guid actor, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        usuario.VincularSso(null);
        auditoria.Agregar(new(usuario.Nombre, "sso.desvinculado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    /// <summary>Comprueba y gasta un código, sin guardar.</summary>
    internal bool Usar(Usuario usuario, string? codigo)
    {
        if (!usuario.TieneSegundoFactor || string.IsNullOrWhiteSpace(codigo)) return false;
        if (Paso(usuario, codigo) is { } paso)
        {
            usuario.UsarPaso(paso);
            return true;
        }
        if (!usuario.UsarRecuperacion(codigo)) return false;
        auditoria.Agregar(new(usuario.Nombre, "2fa.recuperacion", null, "Ha usado un código de recuperación", reloj.Ahora()));
        return true;
    }

    private long? Paso(Usuario usuario, string codigo) => usuario.TotpCifrado is null ? null
        : Totp.Verificar(cifrador.Descifrar(usuario.TotpCifrado, usuario.Id, Clave), codigo.Replace(" ", ""), usuario.TotpUltimoPaso, reloj.Ahora());

    internal static void Recifrar(Usuario usuario, ICifrador cifrador) => usuario.Recifrar(c => cifrador.Recifrar(c, usuario.Id, Clave));
}
