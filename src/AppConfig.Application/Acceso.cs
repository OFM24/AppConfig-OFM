using AppConfig.Domain;
using AppConfig.Domain.Puertos;

namespace AppConfig.Application;

public sealed record Contexto(Usuario Usuario, Proyecto Proyecto, Entorno Entorno)
{
    public Autoria Autoria => new(Usuario.Nombre, Usuario.Nombre);
    public string Ambito => $"{Proyecto.Clave}/{Entorno.Nombre}";
}

/// <summary>Autorización de las personas. Todos los casos de uso pasan por aquí, sea cual sea la entrada.</summary>
public class Acceso(IUsuarioRepository usuarios, IProyectoRepository proyectos)
{
    public async Task<Usuario> UsuarioAsync(Guid actor, CancellationToken ct) =>
        await usuarios.ObtenerAsync(actor, ct) is { Activo: true } usuario
            ? usuario
            : throw new AccesoDenegadoException("La cuenta no está activa.");

    public async Task<Usuario> AdministradorAsync(Guid actor, CancellationToken ct) =>
        await UsuarioAsync(actor, ct) is { EsAdmin: true } usuario
            ? usuario
            : throw new AccesoDenegadoException("Solo un administrador puede hacer esto.");

    public async Task<Proyecto> ProyectoAsync(string proyecto, CancellationToken ct) =>
        await proyectos.BuscarAsync(proyecto, ct) ?? throw new NoEncontradoException("El proyecto no existe.");

    /// <summary>A quien no puede leer el entorno se le responde como si no existiera.</summary>
    public async Task<Contexto> EntornoAsync(Guid actor, string proyecto, string entorno, Nivel minimo, CancellationToken ct)
    {
        var usuario = await UsuarioAsync(actor, ct);
        var encontrado = await proyectos.BuscarAsync(proyecto, ct);
        var destino = encontrado?.BuscarEntorno(entorno);
        if (destino is null || usuario.NivelEn(destino.Id) is not { } nivel)
            throw new NoEncontradoException("El entorno no existe.");
        return nivel >= minimo
            ? new(usuario, encontrado!, destino)
            : throw new AccesoDenegadoException($"Solo tienes permiso de lectura en {proyecto}/{entorno}.");
    }
}
