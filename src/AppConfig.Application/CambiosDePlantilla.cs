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
    public Task GuardarAsync(CancellationToken ct) => GuardarAsync(Cerrojo.Plantilla, ct);

    /// <summary>Para cambiar qué entornos están protegidos: espera también a las publicaciones del proyecto.</summary>
    /// <inheritdoc cref="GuardarAsync(CancellationToken)"/>
    public Task GuardarProteccionAsync(Proyecto proyecto, CancellationToken ct) => GuardarAsync(Cerrojo.Proteger(proyecto.Id), ct);

    private Task GuardarAsync(Cerrojo cerrojo, CancellationToken ct) =>
        trabajo.EnExclusivaAsync(
            cerrojo,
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
