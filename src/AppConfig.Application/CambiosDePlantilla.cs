using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>
/// Guarda los cambios que pueden dejar al panel sin administradores, o a un entorno protegido sin quien apruebe: quitar permisos, degradar o
/// desactivar a alguien y proteger un entorno.
/// </summary>
public class CambiosDePlantilla(IUsuarioRepository usuarios, IProyectoRepository proyectos, IUnidadTrabajo trabajo)
{
    /// <exception cref="DominioException">Faltaría alguien. No se guarda nada.</exception>
    public Task GuardarAsync(CancellationToken ct) =>
        trabajo.EnExclusivaAsync(
            Cerrojo.Plantilla,
            async () =>
            {
                var antes = await LeerAsync(ct);
                await trabajo.GuardarAsync(ct);
                (await LeerAsync(ct)).ComprobarDesde(antes);
            },
            ct
        );

    private async Task<Plantilla> LeerAsync(CancellationToken ct) =>
        new(await usuarios.ListarAsync(ct), await proyectos.ProtegidosAsync(ct));
}
