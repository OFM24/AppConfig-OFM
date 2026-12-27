using AppConfig.Application.Puertos;
using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

/// <summary>Configuración final de una aplicación, con los secretos descifrados.</summary>
public sealed record ConfiguracionResuelta(string Proyecto, string Entorno, string Etiqueta, IReadOnlyList<ValorResuelto> Valores);
public sealed record ValorResuelto(string Clave, TipoEntrada Tipo, string Valor)
{
    public override string ToString() => $"{Clave} ({Tipo})"; // Sin el valor: puede ser un secreto.
}

/// <summary>Lo que usan las aplicaciones con su API key. Solo lectura.</summary>
public class ConsumirConfiguracion(IApiKeyRepository keys, IProyectoRepository proyectos, IConfiguracionRepository configuraciones, ICifrador cifrador, TimeProvider reloj)
{
    private static readonly TimeSpan PrecisionUso = TimeSpan.FromMinutes(1);

    /// <summary>Devuelve null si la clave no existe, ha caducado o está revocada.</summary>
    public async Task<ApiKey?> AutenticarAsync(string valor, CancellationToken ct = default)
    {
        var ahora = reloj.Ahora();
        if (!valor.StartsWith(ApiKey.Prefijo, StringComparison.Ordinal)
            || await keys.BuscarPorHashAsync(Credenciales.Hash(valor), ct) is not { } key || !key.EstaVigente(ahora)) return null;
        // Con precisión de un minuto, para que el sondeo no escriba en cada petición.
        if (!(ahora - key.UltimoUso < PrecisionUso)) await keys.RegistrarUsoAsync(key.Id, ahora, ct);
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

    public async Task<ConfiguracionResuelta> ObtenerAsync(Guid entornoId, CancellationToken ct = default)
    {
        var proyecto = await ProyectoAsync(entornoId, ct);
        var entorno = proyecto.Entornos.Single(e => e.Id == entornoId);
        var todas = await configuraciones.ObtenerAsync([proyecto.Base.Id, entornoId], ct);
        var configuracionBase = todas.Single(c => c.EntornoId == proyecto.Base.Id);
        var propia = todas.Single(c => c.EntornoId == entornoId);
        var valores = Herencia.Resolver(configuracionBase, entorno.EsBase ? null : propia).Select(e => new ValorResuelto(e.Entrada.Clave, e.Entrada.Tipo,
            e.Entrada.Tipo == TipoEntrada.Secreto ? cifrador.Descifrar(e.Entrada.Valor, e.Origen, e.Entrada.Clave) : e.Entrada.Valor)).ToList();
        return new(proyecto.Clave, entorno.Nombre, Etiqueta(entornoId, configuracionBase.Version, propia.Version), valores);
    }

    // Lleva el entorno porque la URL es la misma para todas las API keys.
    private static string Etiqueta(Guid entornoId, int versionBase, int version) => $"{entornoId:N}-{versionBase}-{version}";

    private async Task<Proyecto> ProyectoAsync(Guid entornoId, CancellationToken ct) =>
        await proyectos.BuscarPorEntornoAsync(entornoId, ct) ?? throw new NoEncontradoException("El entorno ya no existe.");
}
