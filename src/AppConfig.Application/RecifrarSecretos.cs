using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>
/// Pasa a la clave maestra actual todo lo cifrado con las anteriores: valores vigentes, historial, propuestas y segundos factores.
/// Se puede interrumpir y repetir, y las aplicaciones siguen funcionando mientras tanto.
/// </summary>
public class RecifrarSecretos(
    IProyectoRepository proyectos,
    IConfiguracionRepository configuraciones,
    IPropuestaRepository propuestas,
    IUsuarioRepository usuarios,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    ICifrador cifrador,
    TimeProvider reloj
)
{
    private const int VueltasMaximo = 10;

    /// <summary>Devuelve cuántos elementos ha cambiado.</summary>
    public async Task<int> EjecutarAsync(CancellationToken ct = default)
    {
        var total = 0;
        // Alguien puede publicar a la vez con secretos sin recifrar: se repasa hasta que una vuelta no encuentre nada.
        for (var vuelta = 0; vuelta < VueltasMaximo; vuelta++)
        {
            var (cambiados, conflictos) = await VueltaAsync(ct);
            total += cambiados;
            if (cambiados + conflictos > 0)
                continue;
            auditoria.Agregar(new("sistema", "secretos.recifrados", null, $"{total} elementos", reloj.Ahora()));
            await trabajo.GuardarAsync(ct);
            return total;
        }
        throw new ConflictoException("Se está publicando sin parar y no se ha podido terminar. Vuelve a ejecutarlo.");
    }

    private async Task<(int Cambiados, int Conflictos)> VueltaAsync(CancellationToken ct)
    {
        var (cambiados, conflictos) = (0, 0);
        // De uno en uno: el historial entero puede no caber en memoria.
        foreach (var entorno in (await proyectos.ListarAsync(ct)).SelectMany(p => p.Entornos).Select(e => e.Id).ToList())
            await GuardarAsync(async () =>
            {
                var c = (await configuraciones.ObtenerAsync([entorno], ct)).SingleOrDefault();
                return Cambiar(c?.Entradas, entorno, f => c!.Recifrar(f));
            });
        foreach (var (entorno, numero) in await configuraciones.TodasLasVersionesAsync(ct))
            await GuardarAsync(async () =>
            {
                var v = await configuraciones.ObtenerVersionParaCambiarAsync(entorno, numero, ct);
                return Cambiar(v?.Entradas, entorno, f => v!.Recifrar(f));
            });
        foreach (var id in await propuestas.TodasAsync(ct))
            await GuardarAsync(async () =>
            {
                var p = await propuestas.ObtenerAsync(id, ct);
                return Cambiar(p?.Cambios.Select(c => c.Entrada).OfType<Entrada>(), p?.EntornoId ?? default, f => p!.Recifrar(f));
            });
        foreach (var id in (await usuarios.ListarAsync(ct)).Where(u => u.TotpCifrado is not null).Select(u => u.Id).ToList())
            await GuardarAsync(async () =>
            {
                var u = await usuarios.ObtenerAsync(id, ct);
                var antes = u?.TotpCifrado;
                if (u is not null)
                    SegundoFactor.Recifrar(u, cifrador);
                return antes != u?.TotpCifrado;
            });
        return (cambiados, conflictos);

        bool Cambiar(IEnumerable<Entrada>? entradas, Guid entorno, Action<Func<Entrada, Entrada>> aplicar)
        {
            Entrada Recifrar(Entrada e) => e.Recifrar((clave, cifrado) => cifrador.Recifrar(cifrado, entorno, clave));
            if (entradas is null || entradas.All(e => Recifrar(e) == e))
                return false;
            aplicar(Recifrar);
            return true;
        }

        async Task GuardarAsync(Func<Task<bool>> cambiar)
        {
            try
            {
                if (!await cambiar())
                    return;
                await trabajo.GuardarAsync(ct);
                cambiados++;
            }
            catch (ConflictoException)
            {
                conflictos++;
            }
            finally
            {
                trabajo.Olvidar();
            }
        }
    }
}
