namespace AppConfig.Application.Puertos;

/// <summary>Cifrado de secretos. El entorno y la clave quedan ligados al resultado: copiado a otro sitio no se puede descifrar.</summary>
public interface ICifrador
{
    string Cifrar(string texto, Guid entornoId, string clave);
    string Descifrar(string cifrado, Guid entornoId, string clave);

    /// <summary>Lo cifra con la clave maestra actual, o lo devuelve igual si ya lo está. El mismo texto cifrado da siempre el mismo resultado.</summary>
    string Recifrar(string cifrado, Guid entornoId, string clave);
}

public interface IHasherPassword
{
    string Hash(string password);
    bool Verificar(string hash, string? password);
}

/// <summary>Despierta a las aplicaciones conectadas a esta instancia cuando cambia un proyecto.</summary>
public interface INotificadorCambios
{
    void Avisar(Guid proyectoId);

    /// <summary>Se completa con el próximo aviso. Pídela antes de leer el estado, para no perder un cambio entre medias.</summary>
    Task EsperarAsync(Guid proyectoId);
}

public interface IEsquemasJson
{
    /// <exception cref="Domain.DominioException">El esquema no es válido.</exception>
    void Comprobar(string esquema);
    bool Cumple(string valor, string esquema);
}
