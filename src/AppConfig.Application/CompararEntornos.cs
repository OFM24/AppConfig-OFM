using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Clave que no vale lo mismo en dos entornos. De los secretos solo se dice que son distintos.</summary>
/// <param name="TipoDe">Null si no existe en ese entorno.</param>
/// <param name="Copiable">False: es un secreto que esta persona no puede ver en el origen.</param>
public sealed record DiferenciaEntornos(string Clave, TipoEntrada? TipoDe, string? De, TipoEntrada? TipoA, string? A, bool Copiable);
public sealed record Comparacion(int VersionDestino, IReadOnlyList<DiferenciaEntornos> Diferencias);

public class CompararEntornos(Acceso acceso, IConfiguracionRepository configuraciones, IAuditoriaRepository auditoria, ICifrador cifrador, Publicador publicador, TimeProvider reloj)
{
    public async Task<Comparacion> CompararAsync(Guid actor, string proyecto, string de, string a, CancellationToken ct = default)
    {
        var origen = await acceso.EntornoAsync(actor, proyecto, de, Nivel.Lector, ct);
        var destino = await acceso.EntornoAsync(actor, proyecto, a, Nivel.Lector, ct);
        var (configuracionBase, propias) = await CargarAsync(origen, destino, ct);
        var (izquierda, derecha) = (Efectivas(configuracionBase, propias[0]), Efectivas(configuracionBase, propias[1]));
        var diferencias = izquierda.Keys.Union(derecha.Keys, Entrada.Comparador).Order(Entrada.Comparador)
            .Select(c => (Clave: c, De: izquierda.GetValueOrDefault(c), A: derecha.GetValueOrDefault(c)))
            .Where(x => x.De?.Entrada.Tipo != x.A?.Entrada.Tipo || Claro(x.De) != Claro(x.A))
            .Select(x => new DiferenciaEntornos(x.Clave, x.De?.Entrada.Tipo, GestionConfiguracion.Mostrar(x.De?.Entrada), x.A?.Entrada.Tipo, GestionConfiguracion.Mostrar(x.A?.Entrada), PuedeCopiar(origen.Usuario, x.De))).ToList();
        return new((propias[1] ?? configuracionBase).Version, diferencias);

        string? Claro(EntradaEfectiva? e) => e is null ? null : Resolucion.EnClaro(e, cifrador, tolerante: true);
    }

    /// <summary>Deja esas claves en el destino como están en el origen. Los secretos se copian sin mostrarlos, y solo si la persona podría verlos.</summary>
    public async Task<ResultadoPublicacion> CopiarAsync(Guid actor, string proyecto, string de, string a, IReadOnlyCollection<string> claves, int versionEsperada, string? comentario, CancellationToken ct = default)
    {
        var origen = await acceso.EntornoAsync(actor, proyecto, de, Nivel.Lector, ct);
        var destino = await acceso.EntornoAsync(actor, proyecto, a, Nivel.Editor, ct);
        if (origen.Entorno.Id == destino.Entorno.Id) throw new DominioException("Elige dos entornos distintos.");
        var (configuracionBase, propias) = await CargarAsync(origen, destino, ct);
        var efectivas = Efectivas(configuracionBase, propias[0]);
        var enBase = configuracionBase.Entradas.Select(e => e.Clave).ToHashSet(Entrada.Comparador);
        var cambios = claves.Select(clave =>
        {
            // Si el origen no la tiene, el destino tampoco: hay que excluirla cuando viene de la base.
            if (!efectivas.TryGetValue(clave, out var valor)) return enBase.Contains(clave) && !destino.Entorno.EsBase ? Cambio.Excluir(clave) : Cambio.Quitar(clave);
            if (!PuedeCopiar(origen.Usuario, valor)) throw new AccesoDenegadoException($"No puedes copiar el secreto '{valor.Entrada.Clave}': necesitas permiso de edición donde está definido.");
            if (valor.Origen == configuracionBase.EntornoId) return destino.Entorno.EsBase ? Cambio.Definir(valor.Entrada) : Cambio.Quitar(clave); // Los dos pasan a heredarla.
            return Cambio.Definir(Entrada.Crear(valor.Entrada.Clave, valor.Entrada.Tipo, Resolucion.EnClaro(valor, cifrador), (c, v) => cifrador.Cifrar(v, destino.Entorno.Id, c)));
        }).ToList();
        auditoria.Agregar(new(origen.Usuario.Nombre, "config.copiada", destino.Ambito, $"{(cambios.Count == 1 ? "1 clave" : $"{cambios.Count} claves")} de {de}", reloj.Ahora())); // Se guarda junto con la publicación.
        return await publicador.PublicarAsync(destino.Proyecto, destino.Entorno, versionEsperada, _ => cambios, destino.Autoria,
            string.IsNullOrWhiteSpace(comentario) ? $"Copia de {de}" : comentario, ct: ct);
    }

    private static bool PuedeCopiar(Usuario usuario, EntradaEfectiva? valor) => valor?.Entrada.Tipo != TipoEntrada.Secreto || usuario.NivelEn(valor.Origen) == Nivel.Editor;

    private static Dictionary<string, EntradaEfectiva> Efectivas(Configuracion configuracionBase, Configuracion? propia) =>
        Herencia.Resolver(configuracionBase, propia).Where(e => e.Entrada.Tipo != TipoEntrada.Excluida).ToDictionary(e => e.Entrada.Clave, Entrada.Comparador);

    private async Task<(Configuracion Base, Configuracion?[] Propias)> CargarAsync(Contexto origen, Contexto destino, CancellationToken ct)
    {
        var baseId = origen.Proyecto.Base.Id;
        var todas = await configuraciones.ObtenerAsync(new[] { baseId, origen.Entorno.Id, destino.Entorno.Id }.Distinct().ToArray(), ct);
        return (todas.Single(c => c.EntornoId == baseId), [.. new[] { origen, destino }.Select(c => c.Entorno.EsBase ? null : todas.Single(x => x.EntornoId == c.Entorno.Id))]);
    }
}
