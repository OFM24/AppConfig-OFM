using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Une la cuenta de una persona con su usuario del SSO. Siempre lo pide ella, con la sesión abierta.</summary>
public class VinculoSso(
    Acceso acceso,
    IUsuarioRepository usuarios,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    TimeProvider reloj
)
{
    public async Task VincularAsync(Guid actor, string ssoId, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        if (await usuarios.BuscarPorSsoAsync(ssoId, ct) is { } otro && otro.Id != actor)
            throw new ConflictoException("Ese usuario del SSO ya está vinculado a otra cuenta.");
        usuario.VincularSso(ssoId);
        auditoria.Agregar(new(usuario.Nombre, "sso.vinculado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    public async Task DesvincularAsync(Guid actor, CancellationToken ct = default)
    {
        var usuario = await acceso.UsuarioAsync(actor, ct);
        usuario.VincularSso(null);
        auditoria.Agregar(new(usuario.Nombre, "sso.desvinculado", null, null, reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }
}
