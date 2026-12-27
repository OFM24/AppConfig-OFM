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

/// <summary>Credencial con la que una aplicación lee la configuración de un único entorno. No permite escribir.</summary>
public class ApiKey
{
    /// <summary>Permite reconocerla y que los escáneres de secretos la detecten si alguien la publica.</summary>
    public const string Prefijo = "appcfg_";
    public const int NombreMaximo = 100;
    public const int DiasMaximo = 3650;

    private ApiKey() { }

    /// <summary>Crea la clave y devuelve su valor, que no se podrá recuperar después.</summary>
    /// <param name="dias">Null: no caduca.</param>
    public static (ApiKey Key, string Valor) Emitir(Guid entornoId, string nombre, int? dias, string autor, DateTime ahoraUtc)
    {
        if (dias is < 1 or > DiasMaximo) throw new DominioException($"La duración debe estar entre 1 y {DiasMaximo} días.");
        var valor = Credenciales.Generar(Prefijo);
        return (new ApiKey
        {
            EntornoId = entornoId, Nombre = Textos.Obligatorio(nombre, NombreMaximo, "Nombre de la API key"), Hash = Credenciales.Hash(valor),
            Pista = valor[..(Prefijo.Length + 4)], Autor = autor, FechaCreado = ahoraUtc, Expira = dias is { } d ? ahoraUtc.AddDays(d) : null
        }, valor);
    }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid EntornoId { get; private set; }
    public string Nombre { get; private set; } = null!;
    public string Hash { get; private set; } = null!;

    /// <summary>Primeros caracteres, para saber cuál es sin conocerla.</summary>
    public string Pista { get; private set; } = null!;
    public string Autor { get; private set; } = null!;
    public DateTime FechaCreado { get; private set; }
    public DateTime? Expira { get; private set; }
    public DateTime? RevocadaEn { get; private set; }
    public DateTime? UltimoUso { get; private set; }

    public bool EstaVigente(DateTime ahoraUtc) => RevocadaEn is null && !(Expira <= ahoraUtc);
    public void Revocar(DateTime ahoraUtc) => RevocadaEn ??= ahoraUtc;
}

/// <summary>Acceso de una persona al panel. Vive en la base de datos, así que cerrarla surte efecto al momento.</summary>
public class Sesion
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromHours(12);

    private Sesion() { }

    public static (Sesion Sesion, string Valor) Abrir(Guid usuarioId, DateTime ahoraUtc)
    {
        var valor = Credenciales.Generar("");
        return (new Sesion { Hash = Credenciales.Hash(valor), UsuarioId = usuarioId, Expira = ahoraUtc + Vigencia }, valor);
    }

    public string Hash { get; private set; } = null!;
    public Guid UsuarioId { get; private set; }
    public DateTime Expira { get; private set; }
}
