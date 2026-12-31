using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Clave que no vale lo mismo en dos entornos. De los secretos solo se dice que son distintos.</summary>
/// <param name="TipoDe">Null si no existe en ese entorno.</param>
/// <param name="Copiable">False: es un secreto que esta persona no puede ver en el origen.</param>
public sealed record DiferenciaEntornos(string Clave, TipoEntrada? TipoDe, string? De, TipoEntrada? TipoA, string? A, bool Copiable);

public sealed record Comparacion(int VersionDestino, IReadOnlyList<DiferenciaEntornos> Diferencias);

public class CompararEntornos(Acceso acceso, IConfiguracionRepository configuraciones, ICifrador cifrador, Publicador publicador)
{
    public async Task<Comparacion> CompararAsync(Guid actor, string proyecto, string de, string a, CancellationToken ct = default)
    {
        var origen = await acceso.EntornoAsync(actor, proyecto, de, Nivel.Lector, ct);
        var destino = await acceso.EntornoAsync(actor, proyecto, a, Nivel.Lector, ct);
        var leido = await LeerAsync(origen, destino, ct);
        var izquierda = Efectivas(leido.Base, leido.Origen);
        var derecha = Efectivas(leido.Base, leido.Destino);

        var diferencias = new List<DiferenciaEntornos>();
        foreach (var clave in izquierda.Keys.Union(derecha.Keys, Entrada.Comparador).Order(Entrada.Comparador))
        {
            var valorDe = izquierda.GetValueOrDefault(clave);
            var valorA = derecha.GetValueOrDefault(clave);
            if (SonIguales(valorDe, valorA))
                continue;
            diferencias.Add(
                new(
                    clave,
                    valorDe?.Entrada.Tipo,
                    GestionConfiguracion.Mostrar(valorDe?.Entrada),
                    valorA?.Entrada.Tipo,
                    GestionConfiguracion.Mostrar(valorA?.Entrada),
                    PuedeCopiar(origen.Usuario, valorDe)
                )
            );
        }
        return new((leido.Destino ?? leido.Base).Version, diferencias);
    }

    /// <summary>
    /// Deja esas claves en el destino como están en el origen. Los secretos se copian sin mostrarlos, y solo si la persona podría verlos.
    /// </summary>
    public async Task<ResultadoPublicacion> CopiarAsync(
        Guid actor,
        string proyecto,
        string de,
        string a,
        IReadOnlyCollection<string> claves,
        int versionEsperada,
        string? comentario,
        CancellationToken ct = default
    )
    {
        var origen = await acceso.EntornoAsync(actor, proyecto, de, Nivel.Lector, ct);
        var destino = await acceso.EntornoAsync(actor, proyecto, a, Nivel.Editor, ct);
        if (origen.Entorno.Id == destino.Entorno.Id)
            throw new DominioException("Elige dos entornos distintos.");

        var leido = await LeerAsync(origen, destino, ct);
        var efectivas = Efectivas(leido.Base, leido.Origen);
        var cambios = claves
            .Select(clave =>
                efectivas.TryGetValue(clave, out var valor)
                    ? CambioParaCopiar(clave, valor, leido.Base, origen.Usuario, destino.Entorno)
                    : CambioParaNoTener(clave, leido.Base, destino.Entorno)
            )
            .ToList();

        var motivo = string.IsNullOrWhiteSpace(comentario) ? $"Copia de {de}" : comentario;
        var cuantas = cambios.Count == 1 ? "1 clave" : $"{cambios.Count} claves";
        return await publicador.PublicarAsync(
            destino.Proyecto,
            destino.Entorno,
            versionEsperada,
            _ => cambios,
            destino.Autoria,
            motivo,
            "config.copiada",
            $"{cuantas} de {de}",
            ct
        );
    }

    private Cambio CambioParaCopiar(string clave, EntradaEfectiva valor, Configuracion configuracionBase, Usuario usuario, Entorno destino)
    {
        var entrada = valor.Entrada;
        if (!PuedeCopiar(usuario, valor))
            throw new AccesoDenegadoException(
                $"No puedes copiar el secreto '{entrada.Clave}': necesitas permiso de edición donde está definido."
            );
        if (valor.Origen != configuracionBase.EntornoId)
        {
            var claro = Resolucion.EnClaro(valor, cifrador);
            return Cambio.Definir(Entrada.Crear(entrada.Clave, entrada.Tipo, claro, (c, texto) => cifrador.Cifrar(texto, destino.Id, c)));
        }
        return destino.EsBase ? Cambio.Definir(entrada) : Cambio.Quitar(clave); // Los dos pasan a heredarla.
    }

    /// <summary>Si el origen no la tiene, el destino tampoco: hay que excluirla cuando viene de la base.</summary>
    private static Cambio CambioParaNoTener(string clave, Configuracion configuracionBase, Entorno destino)
    {
        var enBase = configuracionBase.Entradas.Any(e => Entrada.Comparador.Equals(e.Clave, clave));
        return enBase && !destino.EsBase ? Cambio.Excluir(clave) : Cambio.Quitar(clave);
    }

    private bool SonIguales(EntradaEfectiva? de, EntradaEfectiva? a) => de?.Entrada.Tipo == a?.Entrada.Tipo && Claro(de) == Claro(a);

    private string? Claro(EntradaEfectiva? valor) => valor is null ? null : Resolucion.EnClaro(valor, cifrador, tolerante: true);

    private static bool PuedeCopiar(Usuario usuario, EntradaEfectiva? valor) =>
        valor?.Entrada.Tipo != TipoEntrada.Secreto || usuario.NivelEn(valor.Origen) == Nivel.Editor;

    private static Dictionary<string, EntradaEfectiva> Efectivas(Configuracion configuracionBase, Configuracion? propia) =>
        Herencia
            .Resolver(configuracionBase, propia)
            .Where(e => e.Entrada.Tipo != TipoEntrada.Excluida)
            .ToDictionary(e => e.Entrada.Clave, Entrada.Comparador);

    /// <summary>Origen y destino son null cuando son la propia base.</summary>
    private sealed record Leido(Configuracion Base, Configuracion? Origen, Configuracion? Destino);

    private async Task<Leido> LeerAsync(Contexto origen, Contexto destino, CancellationToken ct)
    {
        var baseId = origen.Proyecto.Base.Id;
        Guid[] entornos = [baseId, origen.Entorno.Id, destino.Entorno.Id];
        var todas = (await configuraciones.ObtenerAsync([.. entornos.Distinct()], ct)).ToDictionary(c => c.EntornoId);
        return new(todas[baseId], Propia(origen.Entorno), Propia(destino.Entorno));

        Configuracion? Propia(Entorno entorno) => entorno.EsBase ? null : todas[entorno.Id];
    }
}
