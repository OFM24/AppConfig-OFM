using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>El segundo factor de cada persona: lo activa y lo quita ella misma, y se le pide al entrar.</summary>
public class SegundoFactor(
    Acceso acceso,
    IAccesoRepository accesos,
    IAuditoriaRepository auditoria,
    ICifrador cifrador,
    IUnidadTrabajo trabajo,
    TimeProvider reloj
)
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
        if (Paso(usuario, codigo) is not { } paso)
            throw new DominioException("El código no es correcto. Comprueba la hora del móvil.");
        var recuperacion = usuario.ActivarSegundoFactor(paso);
        auditoria.Agregar(new(usuario.Nombre, "2fa.activado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        return recuperacion;
    }

    public async Task QuitarAsync(Guid actor, string codigo, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        if (!await ComprobarAsync(usuario, codigo, ct))
            throw new DominioException("El código no es correcto.");
        usuario.QuitarSegundoFactor();
        auditoria.Agregar(new(usuario.Nombre, "2fa.quitado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    /// <summary>
    /// Comprueba y gasta un código, de la aplicación o de recuperación. Si acierta, lo guarda quien llama junto con lo que haga después. Si falla,
    /// guarda aquí el intento y lo deja en la auditoría.
    /// </summary>
    internal async Task<bool> ComprobarAsync(Usuario usuario, string? codigo, CancellationToken ct)
    {
        // Solo llega aquí quien ya sabe la contraseña o ya ha entrado: este límite no sirve para dejar fuera al dueño.
        var intentos = await accesos.IntentosAsync(usuario.Id, IntentosAcceso.SegundoFactor, ct);
        if (intentos is null)
            accesos.Agregar(intentos = new(usuario.Id, IntentosAcceso.SegundoFactor));
        var ahora = reloj.Ahora();
        if (!intentos.Bloqueado(ahora) && Usar(usuario, codigo))
        {
            accesos.OlvidarIntentos(usuario.Id, [IntentosAcceso.SegundoFactor]);
            return true;
        }
        if (intentos.Fallar(ahora))
            auditoria.Agregar(new(usuario.Nombre, "acceso.bloqueado", null, "Demasiados códigos incorrectos", ahora));
        auditoria.Agregar(new(usuario.Nombre, "acceso.fallido", null, "Código del segundo factor incorrecto", ahora));
        await trabajo.GuardarAsync(ct);
        return false;
    }

    private bool Usar(Usuario usuario, string? codigo)
    {
        if (!usuario.TieneSegundoFactor || string.IsNullOrWhiteSpace(codigo))
            return false;
        if (Paso(usuario, codigo) is { } paso)
        {
            usuario.UsarPaso(paso);
            return true;
        }
        if (!usuario.UsarRecuperacion(codigo))
            return false;
        auditoria.Agregar(new(usuario.Nombre, "2fa.recuperacion", null, "Ha usado un código de recuperación", reloj.Ahora()));
        return true;
    }

    private long? Paso(Usuario usuario, string codigo) =>
        usuario.TotpCifrado is null
            ? null
            : Totp.Verificar(
                cifrador.Descifrar(usuario.TotpCifrado, usuario.Id, Clave),
                codigo.Replace(" ", ""),
                usuario.TotpUltimoPaso,
                reloj.Ahora()
            );

    internal static void Recifrar(Usuario usuario, ICifrador cifrador) => usuario.Recifrar(c => cifrador.Recifrar(c, usuario.Id, Clave));
}
