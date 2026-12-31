using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <param name="Mia">La persona que pregunta es su responsable: puede retirarla, pero no aprobarla.</param>
/// <param name="Cambios">Respecto a lo vigente ahora mismo.</param>
public sealed record PropuestaVisible(
    Guid Id,
    string Autor,
    string? Comentario,
    DateTime Fecha,
    EstadoPropuesta Estado,
    string? Revisor,
    DateTime? FechaRevision,
    bool Mia,
    IReadOnlyList<DiferenciaVisible>? Cambios
);

public class GestionPropuestas(
    Acceso acceso,
    IPropuestaRepository propuestas,
    IConfiguracionRepository configuraciones,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    Publicador publicador,
    TimeProvider reloj
)
{
    public const int Maximo = 50;

    public async Task<IReadOnlyList<PropuestaVisible>> ListarAsync(
        Guid actor,
        string proyecto,
        string entorno,
        CancellationToken ct = default
    )
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        var vigente = (await configuraciones.ObtenerAsync([contexto.Entorno.Id], ct))
            .Single()
            .Entradas.ToDictionary(e => e.Clave, Entrada.Comparador);
        return (await propuestas.ListarAsync([contexto.Entorno.Id], false, Maximo, ct)).Select(Ver).ToList();

        PropuestaVisible Ver(Propuesta p) =>
            new(
                p.Id,
                p.Autor,
                p.Comentario,
                p.Fecha,
                p.Estado,
                p.Revisor,
                p.FechaRevision,
                p.EsDe(contexto.Usuario.Nombre),
                p.Estado == EstadoPropuesta.Pendiente ? Diferencias(p) : null
            );

        List<DiferenciaVisible> Diferencias(Propuesta p) =>
            p
                .Cambios.Select(c => GestionConfiguracion.Mostrar(new Diferencia(c.Clave, vigente.GetValueOrDefault(c.Clave), c.Entrada)))
                .ToList();
    }

    /// <summary>La publica. Devuelve el número de versión.</summary>
    public async Task<int> AprobarAsync(Guid actor, string proyecto, string entorno, Guid id, CancellationToken ct = default)
    {
        var (contexto, propuesta) = await BuscarAsync(actor, proyecto, entorno, id, ct);
        return await publicador.AprobarAsync(contexto.Proyecto, contexto.Entorno, propuesta, contexto.Usuario.Nombre, ct);
    }

    /// <summary>La rechaza o, si es propia, la retira.</summary>
    public async Task RechazarAsync(Guid actor, string proyecto, string entorno, Guid id, CancellationToken ct = default)
    {
        var (contexto, propuesta) = await BuscarAsync(actor, proyecto, entorno, id, ct);
        propuesta.Rechazar(contexto.Usuario.Nombre, reloj.Ahora());
        var accion = "propuesta." + propuesta.Estado.ToString().ToLowerInvariant();
        auditoria.Agregar(new(contexto.Usuario.Nombre, accion, contexto.Ambito, $"de {propuesta.Autor}", reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
    }

    private async Task<(Contexto, Propuesta)> BuscarAsync(Guid actor, string proyecto, string entorno, Guid id, CancellationToken ct)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        if (await propuestas.ObtenerAsync(id, ct) is not { } propuesta || propuesta.EntornoId != contexto.Entorno.Id)
            throw new NoEncontradoException("La propuesta no existe.");
        return (contexto, propuesta);
    }
}
