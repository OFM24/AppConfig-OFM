using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace AppConfig.Domain;

/// <summary>Valores aleatorios de 256 bits. Se guarda solo su hash; por su entropía basta SHA-256.</summary>
public static class Credenciales
{
    public static string Generar(string prefijo) => prefijo + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string valor) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
}

public enum Alcance
{
    /// <summary>Lee toda la configuración, incluidos los secretos.</summary>
    Lectura = 1,

    /// <summary>Publica cambios, pero no puede leer nada.</summary>
    Escritura = 2,

    /// <summary>Solo pregunta por los flags.</summary>
    Flags = 3,
}

/// <summary>Credencial de una aplicación para un único entorno. Hace una sola cosa: la que diga su <see cref="Alcance"/>.</summary>
public class ApiKey
{
    /// <summary>Permite reconocerla y que los escáneres de secretos la detecten si alguien la publica.</summary>
    public const string Prefijo = "appcfg_";

    /// <summary>Distintos del de lectura, para que una versión anterior del servidor, que no conoce los alcances, las rechace.</summary>
    public const string PrefijoEscritura = "appcfgw_",
        PrefijoFlags = "appcfgf_";
    public const int NombreMaximo = 100;
    public static readonly TimeSpan AvisoCaducidad = TimeSpan.FromDays(30);
    public const int DiasMaximo = 3650;

    private ApiKey() { }

    /// <summary>Crea la clave y devuelve su valor, que no se podrá recuperar después.</summary>
    /// <param name="dias">Null: no caduca.</param>
    /// <param name="limite">Solo para las de escritura: puede cambiar esa clave y las que cuelgan de ella ("Smtp" incluye "Smtp:Host"). Null: todas.</param>
    public static (ApiKey Key, string Valor) Emitir(
        Guid entornoId,
        string nombre,
        int? dias,
        string autor,
        DateTime ahoraUtc,
        Alcance alcance = Alcance.Lectura,
        string? limite = null
    )
    {
        if (!Enum.IsDefined(alcance))
            throw new DominioException("El alcance de la API key no existe.");
        limite = string.IsNullOrWhiteSpace(limite) ? null : Entrada.ValidarClave(limite);
        if (limite is not null && alcance != Alcance.Escritura)
            throw new DominioException("Solo se pueden limitar a unas claves las API keys de escritura.");
        if (dias is < 1 or > DiasMaximo)
            throw new DominioException($"La duración debe estar entre 1 y {DiasMaximo} días.");
        var prefijo = alcance switch
        {
            Alcance.Escritura => PrefijoEscritura,
            Alcance.Flags => PrefijoFlags,
            _ => Prefijo,
        };
        var valor = Credenciales.Generar(prefijo);
        return (
            new ApiKey
            {
                EntornoId = entornoId,
                Nombre = Textos.Obligatorio(nombre, NombreMaximo, "Nombre de la API key"),
                Hash = Credenciales.Hash(valor),
                Pista = valor[..(prefijo.Length + 4)],
                Alcance = alcance,
                Limite = limite,
                Autor = autor,
                FechaCreado = ahoraUtc,
                Expira = dias is { } d ? ahoraUtc.AddDays(d) : null,
            },
            valor
        );
    }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EntornoId { get; private set; }
    public string Nombre { get; private set; } = null!;
    public string Hash { get; private set; } = null!;

    public Alcance Alcance { get; private set; } = Alcance.Lectura;
    public string? Limite { get; private set; }

    /// <summary>Primeros caracteres, para saber cuál es sin conocerla.</summary>
    public string Pista { get; private set; } = null!;
    public string Autor { get; private set; } = null!;
    public DateTime FechaCreado { get; private set; }
    public DateTime? Expira { get; private set; }
    public DateTime? RevocadaEn { get; private set; }
    public DateTime? UltimoUso { get; private set; }

    public bool EstaVigente(DateTime ahoraUtc) => RevocadaEn is null && !(Expira <= ahoraUtc);

    public bool CaducaPronto(DateTime ahoraUtc) => EstaVigente(ahoraUtc) && Expira <= ahoraUtc + AvisoCaducidad;

    public bool PuedeCambiar(string clave) =>
        Alcance == Alcance.Escritura
        && (
            Limite is null || Entrada.Comparador.Equals(clave, Limite) || clave.StartsWith(Limite + ":", StringComparison.OrdinalIgnoreCase)
        );

    public void Revocar(DateTime ahoraUtc) => RevocadaEn ??= ahoraUtc;
}

/// <summary>Acceso de una persona al panel. Vive en la base de datos, así que cerrarla surte efecto al momento.</summary>
public class Sesion
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromHours(12);

    /// <summary>Tiempo para escribir el código del segundo factor.</summary>
    public static readonly TimeSpan VigenciaPendiente = TimeSpan.FromMinutes(5);

    private Sesion() { }

    public static (Sesion Sesion, string Valor) Abrir(Guid usuarioId, DateTime ahoraUtc)
    {
        var valor = Credenciales.Generar("");
        return (
            new Sesion
            {
                Hash = Credenciales.Hash(valor),
                UsuarioId = usuarioId,
                Expira = ahoraUtc + Vigencia,
            },
            valor
        );
    }

    /// <summary>A la espera del segundo factor. Se guarda con otro hash, así que su valor no sirve como sesión.</summary>
    public static (Sesion Sesion, string Valor) AbrirPendiente(Guid usuarioId, DateTime ahoraUtc)
    {
        var valor = Credenciales.Generar("");
        return (
            new Sesion
            {
                Hash = HashPendiente(valor),
                UsuarioId = usuarioId,
                Expira = ahoraUtc + VigenciaPendiente,
            },
            valor
        );
    }

    public static string HashPendiente(string valor) => Credenciales.Hash("2fa:" + valor);

    public string Hash { get; private set; } = null!;
    public Guid UsuarioId { get; private set; }
    public DateTime Expira { get; private set; }
}
