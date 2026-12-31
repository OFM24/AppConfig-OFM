using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Configuración final de una aplicación, con los secretos descifrados.</summary>
public sealed record ConfiguracionResuelta(string Proyecto, string Entorno, string Etiqueta, IReadOnlyList<ValorResuelto> Valores);

public sealed record FlagEvaluado(string Clave, ResultadoFlag? Resultado);

public sealed record ValorResuelto(string Clave, TipoEntrada Tipo, string Valor)
{
    public override string ToString() => $"{Clave} ({Tipo})"; // Sin el valor: puede ser un secreto.
}

/// <summary>Lo que usan las aplicaciones con su API key.</summary>
public class ConsumirConfiguracion(
    IApiKeyRepository keys,
    IProyectoRepository proyectos,
    IConfiguracionRepository configuraciones,
    ILecturaRepository lecturas,
    IOrigenPeticion origen,
    ICifrador cifrador,
    Publicador publicador,
    TimeProvider reloj
)
{
    private static readonly TimeSpan PrecisionUso = TimeSpan.FromMinutes(1);

    /// <summary>Devuelve null si la clave no existe, ha caducado o está revocada.</summary>
    public async Task<ApiKey?> AutenticarAsync(string valor, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora();
        if (
            !valor.StartsWith("appcfg", StringComparison.Ordinal)
            || await keys.BuscarPorHashAsync(Credenciales.Hash(valor), ct) is not { } key
            || !key.EstaVigente(ahora)
        )
            return null;
        // Con precisión de un minuto, para que el sondeo no escriba en cada petición.
        if (!(ahora - key.UltimoUso < PrecisionUso))
            await keys.RegistrarUsoAsync(key.Id, ahora, ct);
        return key;
    }

    public async Task<bool> SigueVigenteAsync(Guid keyId, CancellationToken ct = default) =>
        await keys.ObtenerAsync(keyId, ct) is { } key && key.EstaVigente(reloj.Ahora());

    /// <summary>Cambia cuando cambia el entorno o su base. No lee los valores: sirve para responder "sin cambios" casi gratis.</summary>
    public async Task<(Guid ProyectoId, string Etiqueta)> EstadoAsync(Guid entornoId, CancellationToken ct = default)
    {
        var proyecto = await ProyectoAsync(entornoId, ct);
        var versiones = await configuraciones.VersionesVigentesAsync([proyecto.Base.Id, entornoId], ct);
        return (proyecto.Id, Etiqueta(entornoId, versiones[proyecto.Base.Id], versiones[entornoId]));
    }

    /// <summary>La configuración completa. La entrega queda registrada antes de hacerse.</summary>
    public async Task<ConfiguracionResuelta> ObtenerAsync(Guid entornoId, Guid keyId, CancellationToken ct = default)
    {
        var (resuelta, versionBase, version) = await ResolverAsync(entornoId, ct);
        var key = await keys.ObtenerAsync(keyId, ct) ?? throw new NoEncontradoException("La API key ya no existe.");
        await lecturas.RegistrarAsync(
            new(key, $"{resuelta.Proyecto}/{resuelta.Entorno}", versionBase, version, origen.Ip, reloj.Ahora()),
            ct
        );
        return resuelta;
    }

    /// <summary>Publica con una API key de escritura.</summary>
    /// <param name="versionEsperada">Null: sobre la vigente. Los cambios de otras claves se conservan.</param>
    public async Task<ResultadoPublicacion> PublicarAsync(
        Guid entornoId,
        Guid keyId,
        int? versionEsperada,
        IReadOnlyCollection<CambioPedido> pedidos,
        string? comentario,
        CancellationToken ct = default
    )
    {
        var key = await keys.ObtenerAsync(keyId, ct) ?? throw new NoEncontradoException("La API key ya no existe.");
        var cambios = CambioPedido.Preparar(pedidos, entornoId, cifrador);
        if (cambios.FirstOrDefault(c => !key.PuedeCambiar(c.Clave)) is { } ajena)
            throw new AccesoDenegadoException($"Esta API key no puede cambiar '{ajena.Clave}'.");
        var proyecto = await ProyectoAsync(entornoId, ct);
        var autor = "api:" + key.Nombre; // Los nombres de usuario no llevan ":": no se pueden confundir.
        return await publicador.PublicarAsync(
            proyecto,
            proyecto.Entornos.Single(e => e.Id == entornoId),
            versionEsperada,
            _ => cambios,
            new(autor.Length > Usuario.NombreMaximo ? autor[..Usuario.NombreMaximo] : autor, key.Autor),
            comentario,
            ct: ct
        );
    }

    /// <summary>Evalúa los flags para un usuario. <see cref="FlagEvaluado.Resultado"/> es null si hace falta saber quién es.</summary>
    /// <param name="clave">Null: todos.</param>
    public async Task<(string Etiqueta, IReadOnlyList<FlagEvaluado> Flags)> EvaluarFlagsAsync(
        Guid entornoId,
        string? clave,
        string? usuario,
        IReadOnlyDictionary<string, string> atributos,
        CancellationToken ct = default
    )
    {
        var (_, configuracionBase, propia, etiqueta) = await CargarAsync(entornoId, ct);
        var flags = Herencia
            .Resolver(configuracionBase, propia)
            .Select(e => e.Entrada)
            .Where(e => e.Tipo == TipoEntrada.Flag && (clave is null || Entrada.Comparador.Equals(e.Clave, clave)));
        return (etiqueta, flags.Select(f => new FlagEvaluado(f.Clave, Evaluar(f.Clave, f.Valor, usuario, atributos))).ToList());
    }

    /// <summary>Un flag con segmentos, para quien solo entiende sí o no: activo únicamente si lo está para todos.</summary>
    public static bool ParaTodos(ValorResuelto flag) =>
        Evaluar(flag.Clave, flag.Valor, null, new Dictionary<string, string>())?.Valor ?? false;

    private static ResultadoFlag? Evaluar(string clave, string valor, string? usuario, IReadOnlyDictionary<string, string> atributos)
    {
        if (Segmentacion.Leer(valor) is { } segmentacion)
            return segmentacion.Evaluar(clave, usuario, atributos);
        return valor == "true" ? new(true, MotivoFlag.Fijo) : new(false, MotivoFlag.Desactivado);
    }

    private async Task<(ConfiguracionResuelta, int VersionBase, int Version)> ResolverAsync(Guid entornoId, CancellationToken ct)
    {
        var (proyecto, configuracionBase, propia, etiqueta) = await CargarAsync(entornoId, ct);
        var valores = Resolucion
            .Resolver(configuracionBase, propia, cifrador)
            .Valores.OrderBy(v => v.Key, Entrada.Comparador)
            .Select(v => new ValorResuelto(v.Key, v.Value.Tipo, v.Value.Valor!))
            .ToList();
        var nombre = proyecto.Entornos.Single(e => e.Id == entornoId).Nombre;
        return (new(proyecto.Clave, nombre, etiqueta, valores), configuracionBase.Version, (propia ?? configuracionBase).Version);
    }

    private async Task<(Proyecto, Configuracion Base, Configuracion? Propia, string Etiqueta)> CargarAsync(
        Guid entornoId,
        CancellationToken ct
    )
    {
        var proyecto = await ProyectoAsync(entornoId, ct);
        var todas = await configuraciones.ObtenerAsync([proyecto.Base.Id, entornoId], ct);
        var configuracionBase = todas.Single(c => c.EntornoId == proyecto.Base.Id);
        var propia = todas.Single(c => c.EntornoId == entornoId);
        return (
            proyecto,
            configuracionBase,
            propia == configuracionBase ? null : propia,
            Etiqueta(entornoId, configuracionBase.Version, propia.Version)
        );
    }

    // Lleva el entorno porque la URL es la misma para todas las API keys.
    private static string Etiqueta(Guid entornoId, int versionBase, int version) => $"{entornoId:N}-{versionBase}-{version}";

    private async Task<Proyecto> ProyectoAsync(Guid entornoId, CancellationToken ct) =>
        await proyectos.BuscarPorEntornoAsync(entornoId, ct) ?? throw new NoEncontradoException("El entorno ya no existe.");
}
