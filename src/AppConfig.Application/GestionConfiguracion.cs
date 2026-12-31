using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Entrada para mostrar. En los secretos el valor es siempre null: se piden uno a uno con <see cref="GestionConfiguracion.RevelarAsync"/>.</summary>
public sealed record EntradaVisible(
    string Clave,
    TipoEntrada Tipo,
    string? Valor,
    bool Heredada,
    bool Sobrescribe,
    string? ValorBase,
    TipoEntrada? TipoBase
);

public sealed record ConfiguracionVisible(
    string Proyecto,
    string Entorno,
    int Version,
    bool Protegido,
    IReadOnlyList<EntradaVisible> Entradas
);

public sealed record DiferenciaVisible(string Clave, TipoEntrada Tipo, string Cambio, string? Antes, string? Despues);

public sealed record VersionVisible(int Numero, string Autor, string? Comentario, DateTime Fecha, IReadOnlyList<DiferenciaVisible> Cambios);

/// <summary>Cambio pedido por el usuario, con los secretos aún en claro.</summary>
/// <param name="Quitar">Deja de definirla aquí: si la base la tiene, se hereda.</param>
/// <param name="Excluir">No recibir la que hay en la base.</param>
public sealed record CambioPedido(string Clave, TipoEntrada? Tipo = null, string? Valor = null, bool Quitar = false, bool Excluir = false)
{
    /// <summary>Cifra los secretos para ese entorno.</summary>
    internal static IReadOnlyList<Cambio> Preparar(IReadOnlyCollection<CambioPedido> pedidos, Guid entornoId, ICifrador cifrador)
    {
        if (pedidos.Any(p => p is null))
            throw new DominioException("La lista de cambios contiene elementos vacíos.");
        return pedidos.Select(p => p.Preparar(entornoId, cifrador)).ToList();
    }

    private Cambio Preparar(Guid entornoId, ICifrador cifrador)
    {
        if (Quitar)
            return Cambio.Quitar(Clave);
        if (Excluir)
            return Cambio.Excluir(Clave);
        return Cambio.Definir(Entrada.Crear(Clave, Tipo ?? default, Valor, (clave, valor) => cifrador.Cifrar(valor, entornoId, clave)));
    }

    public override string ToString() => $"{Clave} ({Tipo})"; // Sin el valor: puede ser un secreto.
}

public class GestionConfiguracion(
    Acceso acceso,
    IConfiguracionRepository configuraciones,
    IAuditoriaRepository auditoria,
    IUnidadTrabajo trabajo,
    ICifrador cifrador,
    Publicador publicador,
    TimeProvider reloj
)
{
    public const int HistorialPagina = 50;

    public async Task<ConfiguracionVisible> VerAsync(Guid actor, string proyecto, string entorno, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        var (configuracionBase, propia) = await CargarAsync(contexto, ct);
        var entradas = Herencia
            .Resolver(configuracionBase, propia)
            .Select(e => new EntradaVisible(
                e.Entrada.Clave,
                e.Entrada.Tipo,
                Mostrar(e.Entrada),
                e.Heredada,
                e.ValorBase is not null,
                Mostrar(e.ValorBase),
                e.ValorBase?.Tipo
            ))
            .ToList();
        return new(
            contexto.Proyecto.Clave,
            contexto.Entorno.Nombre,
            (propia ?? configuracionBase).Version,
            contexto.Entorno.Protegido,
            entradas
        );
    }

    /// <summary>Publica los cambios como una versión nueva o, en un entorno protegido, los propone.</summary>
    public async Task<ResultadoPublicacion> PublicarAsync(
        Guid actor,
        string proyecto,
        string entorno,
        int versionEsperada,
        IReadOnlyCollection<CambioPedido> pedidos,
        string? comentario,
        CancellationToken ct = default
    )
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        var cambios = CambioPedido.Preparar(pedidos, contexto.Entorno.Id, cifrador);
        return await publicador.PublicarAsync(
            contexto.Proyecto,
            contexto.Entorno,
            versionEsperada,
            _ => cambios,
            contexto.Autoria,
            comentario,
            ct: ct
        );
    }

    public async Task<ResultadoPublicacion> RevertirAsync(
        Guid actor,
        string proyecto,
        string entorno,
        int numero,
        int versionEsperada,
        string? comentario,
        CancellationToken ct = default
    )
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        var destino = await VersionAsync(contexto, numero, ct);
        return await publicador.PublicarAsync(
            contexto.Proyecto,
            contexto.Entorno,
            versionEsperada,
            c => c.CambiosHasta(destino),
            contexto.Autoria,
            string.IsNullOrWhiteSpace(comentario) ? $"Vuelve a la versión {numero}" : comentario,
            "config.revertida",
            ct: ct
        );
    }

    public async Task<IReadOnlyList<ResumenVersion>> HistorialAsync(
        Guid actor,
        string proyecto,
        string entorno,
        int? anterioresA,
        CancellationToken ct = default
    )
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        return await configuraciones.HistorialAsync(contexto.Entorno.Id, anterioresA, HistorialPagina, ct);
    }

    public async Task<VersionVisible> VerVersionAsync(
        Guid actor,
        string proyecto,
        string entorno,
        int numero,
        CancellationToken ct = default
    )
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        var version = await VersionAsync(contexto, numero, ct);
        var anterior = await configuraciones.ObtenerVersionAsync(contexto.Entorno.Id, numero - 1, ct);
        return new(version.Numero, version.Autor, version.Comentario, version.Fecha, version.Comparar(anterior).Select(Mostrar).ToList());
    }

    /// <summary>
    /// Descifra un secreto definido en ese mismo entorno. Uno heredado hay que pedirlo en la base, con permiso allí. Queda auditado.
    /// </summary>
    public async Task<string> RevelarAsync(Guid actor, string proyecto, string entorno, string clave, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        var (configuracionBase, propia) = await CargarAsync(contexto, ct);
        var entrada = (propia ?? configuracionBase).Entradas.SingleOrDefault(e =>
            e.Tipo == TipoEntrada.Secreto && Entrada.Comparador.Equals(e.Clave, clave)
        ) ?? throw new NoEncontradoException("Ese secreto no está definido en este entorno.");
        auditoria.Agregar(new(contexto.Usuario.Nombre, "secreto.revelado", contexto.Ambito, entrada.Clave, reloj.Ahora()));
        await trabajo.GuardarAsync(ct); // Antes de devolverlo: sin registro no hay secreto.
        return cifrador.Descifrar(entrada.Valor, contexto.Entorno.Id, entrada.Clave);
    }

    private async Task<(Configuracion Base, Configuracion? Propia)> CargarAsync(Contexto contexto, CancellationToken ct)
    {
        var baseId = contexto.Proyecto.Base.Id;
        var todas = await configuraciones.ObtenerAsync([baseId, contexto.Entorno.Id], ct);
        return (
            todas.Single(c => c.EntornoId == baseId),
            contexto.Entorno.EsBase ? null : todas.Single(c => c.EntornoId == contexto.Entorno.Id)
        );
    }

    private async Task<VersionConfiguracion> VersionAsync(Contexto contexto, int numero, CancellationToken ct) =>
        await configuraciones.ObtenerVersionAsync(contexto.Entorno.Id, numero, ct)
        ?? throw new NoEncontradoException($"La versión {numero} no existe.");

    internal static DiferenciaVisible Mostrar(Diferencia d)
    {
        var cambio = d switch
        {
            { Despues.Tipo: TipoEntrada.Excluida } => "excluida",
            { Antes: null } => "nueva",
            { Despues: null } => "quitada",
            _ => "modificada",
        };
        return new(d.Clave, (d.Despues ?? d.Antes)!.Tipo, cambio, Mostrar(d.Antes), Mostrar(d.Despues));
    }

    internal static string? Mostrar(Entrada? entrada) =>
        entrada is null or { Tipo: TipoEntrada.Secreto or TipoEntrada.Excluida } ? null : entrada.Valor;
}
