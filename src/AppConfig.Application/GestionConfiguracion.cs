using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Entrada para mostrar. En los secretos el valor es siempre null: se piden uno a uno con <see cref="GestionConfiguracion.RevelarAsync"/>.</summary>
public sealed record EntradaVisible(string Clave, TipoEntrada Tipo, string? Valor, bool Heredada, bool Sobrescribe, string? ValorBase);
public sealed record ConfiguracionVisible(string Proyecto, string Entorno, int Version, IReadOnlyList<EntradaVisible> Entradas);
public sealed record DiferenciaVisible(string Clave, TipoEntrada Tipo, string Cambio, string? Antes, string? Despues);
public sealed record VersionVisible(int Numero, string Autor, string? Comentario, DateTime Fecha, IReadOnlyList<DiferenciaVisible> Cambios);

/// <summary>Cambio pedido por el usuario, con los secretos aún en claro.</summary>
public sealed record CambioPedido(string Clave, TipoEntrada Tipo = default, string? Valor = null, bool Quitar = false)
{
    public override string ToString() => $"{Clave} ({Tipo})"; // Sin el valor: puede ser un secreto.
}

public class GestionConfiguracion(Acceso acceso, IConfiguracionRepository configuraciones, IAuditoriaRepository auditoria, IUnidadTrabajo trabajo,
    ICifrador cifrador, INotificadorCambios notificador, TimeProvider reloj)
{
    public const int HistorialPagina = 50;

    public async Task<ConfiguracionVisible> VerAsync(Guid actor, string proyecto, string entorno, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        var (configuracionBase, propia) = await CargarAsync(contexto, ct);
        var entradas = Herencia.Resolver(configuracionBase, propia).Select(e => new EntradaVisible(
            e.Entrada.Clave, e.Entrada.Tipo, Mostrar(e.Entrada), e.Heredada, e.ValorBase is not null, Mostrar(e.ValorBase))).ToList();
        return new(contexto.Proyecto.Clave, contexto.Entorno.Nombre, (propia ?? configuracionBase).Version, entradas);
    }

    /// <summary>Publica los cambios como una versión nueva y devuelve su número.</summary>
    public async Task<int> PublicarAsync(Guid actor, string proyecto, string entorno, int versionEsperada, IReadOnlyCollection<CambioPedido> pedidos, string? comentario, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        if (pedidos.Any(p => p is null)) throw new DominioException("La lista de cambios contiene elementos vacíos.");
        var id = contexto.Entorno.Id;
        var cambios = pedidos.Select(p => p.Quitar
            ? Cambio.Quitar(p.Clave)
            : Cambio.Definir(Entrada.Crear(p.Clave, p.Tipo, p.Valor, (clave, valor) => cifrador.Cifrar(valor, id, clave)))).ToList();
        return await CambiarAsync(contexto, "config.publicada", c => c.Aplicar(cambios, versionEsperada, contexto.Usuario.Nombre, comentario, reloj.Ahora()), ct);
    }

    public async Task<int> RevertirAsync(Guid actor, string proyecto, string entorno, int numero, int versionEsperada, string? comentario, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        var destino = await VersionAsync(contexto, numero, ct);
        return await CambiarAsync(contexto, "config.revertida", c => c.Revertir(destino, versionEsperada, contexto.Usuario.Nombre, comentario, reloj.Ahora()), ct);
    }

    public async Task<IReadOnlyList<ResumenVersion>> HistorialAsync(Guid actor, string proyecto, string entorno, int? anterioresA, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        return await configuraciones.HistorialAsync(contexto.Entorno.Id, anterioresA, HistorialPagina, ct);
    }

    public async Task<VersionVisible> VerVersionAsync(Guid actor, string proyecto, string entorno, int numero, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Lector, ct);
        var version = await VersionAsync(contexto, numero, ct);
        var anterior = await configuraciones.ObtenerVersionAsync(contexto.Entorno.Id, numero - 1, ct);
        return new(version.Numero, version.Autor, version.Comentario, version.Fecha, version.Comparar(anterior).Select(d => new DiferenciaVisible(
            d.Clave, (d.Despues ?? d.Antes)!.Tipo, d.Antes is null ? "nueva" : d.Despues is null ? "quitada" : "modificada", Mostrar(d.Antes), Mostrar(d.Despues))).ToList());
    }

    /// <summary>
    /// Descifra un secreto definido en ese mismo entorno. Uno heredado hay que pedirlo en la base, con permiso allí. Queda auditado.
    /// </summary>
    public async Task<string> RevelarAsync(Guid actor, string proyecto, string entorno, string clave, CancellationToken ct = default)
    {
        var contexto = await acceso.EntornoAsync(actor, proyecto, entorno, Nivel.Editor, ct);
        var (configuracionBase, propia) = await CargarAsync(contexto, ct);
        var entrada = (propia ?? configuracionBase).Entradas.SingleOrDefault(e => e.Tipo == TipoEntrada.Secreto && Entrada.Comparador.Equals(e.Clave, clave))
            ?? throw new NoEncontradoException("Ese secreto no está definido en este entorno.");
        auditoria.Agregar(new(contexto.Usuario.Nombre, "secreto.revelado", contexto.Ambito, entrada.Clave, reloj.Ahora()));
        await trabajo.GuardarAsync(ct); // Antes de devolverlo: sin registro no hay secreto.
        return cifrador.Descifrar(entrada.Valor, contexto.Entorno.Id, entrada.Clave);
    }

    private async Task<int> CambiarAsync(Contexto contexto, string accion, Func<Configuracion, VersionConfiguracion?> cambio, CancellationToken ct)
    {
        // Cambiar la base afecta a todos los entornos; cambiar otro, solo a la relación con la base.
        var ids = contexto.Entorno.EsBase ? contexto.Proyecto.Entornos.Select(e => e.Id).ToArray() : [contexto.Entorno.Id, contexto.Proyecto.Base.Id];
        var todas = await configuraciones.ObtenerAsync(ids, ct);
        var configuracion = todas.Single(c => c.EntornoId == contexto.Entorno.Id);
        if (cambio(configuracion) is not { } version) return configuracion.Version;

        var configuracionBase = todas.Single(c => c.EntornoId == contexto.Proyecto.Base.Id);
        Herencia.ComprobarTipos(configuracionBase, todas.Where(c => c != configuracionBase));
        configuraciones.AgregarVersion(version);
        auditoria.Agregar(new(contexto.Usuario.Nombre, accion, contexto.Ambito, $"v{version.Numero}" + (version.Comentario is null ? "" : ": " + version.Comentario), reloj.Ahora()));
        await trabajo.GuardarAsync(ct);
        notificador.Avisar(contexto.Proyecto.Id);
        return version.Numero;
    }

    private async Task<(Configuracion Base, Configuracion? Propia)> CargarAsync(Contexto contexto, CancellationToken ct)
    {
        var baseId = contexto.Proyecto.Base.Id;
        var todas = await configuraciones.ObtenerAsync([baseId, contexto.Entorno.Id], ct);
        return (todas.Single(c => c.EntornoId == baseId), contexto.Entorno.EsBase ? null : todas.Single(c => c.EntornoId == contexto.Entorno.Id));
    }

    private async Task<VersionConfiguracion> VersionAsync(Contexto contexto, int numero, CancellationToken ct) =>
        await configuraciones.ObtenerVersionAsync(contexto.Entorno.Id, numero, ct) ?? throw new NoEncontradoException($"La versión {numero} no existe.");

    private static string? Mostrar(Entrada? entrada) => entrada is null or { Tipo: TipoEntrada.Secreto } ? null : entrada.Valor;
}
