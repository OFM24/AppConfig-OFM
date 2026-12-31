using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace AppConfig.Sdk;

/// <summary>
/// Última configuración recibida, en un fichero cifrado con AES-256-GCM. Permite arrancar aunque AppConfig no responda.
/// La clave sale de la API key: sin ella, el fichero no sirve; y al cambiarla, se descarta.
/// </summary>
public static class CopiaLocal
{
    private const int Nonce = 12,
        Tag = 16;
    private static readonly byte[] Formato = "appconfig-copia-v1"u8.ToArray();

    /// <summary>Si el fallo indica que AppConfig no está disponible. Una API key rechazada no lo es: usar la copia anularía su revocación.</summary>
    public static bool Sustituye(Exception fallo) =>
        fallo switch
        {
            HttpRequestException { StatusCode: null } or OperationCanceledException or IOException => true,
            HttpRequestException { StatusCode: { } estado } => (int)estado >= 500
                || estado is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
            _ => false,
        };

    public static void Guardar(string ruta, string apiKey, Instantanea configuracion)
    {
        var claro = Encoding.UTF8.GetBytes(configuracion.Etag + "\n" + configuracion.Json);
        var datos = new byte[Nonce + Tag + claro.Length];
        RandomNumberGenerator.Fill(datos.AsSpan(0, Nonce));
        using (var aes = new AesGcm(Clave(apiKey), Tag))
            aes.Encrypt(datos.AsSpan(0, Nonce), claro, datos.AsSpan(Nonce + Tag), datos.AsSpan(Nonce, Tag), Formato);

        ruta = Path.GetFullPath(ruta);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        // Con otro nombre y luego en su sitio: nadie lee un fichero a medias, ni siquiera con varias instancias en la misma carpeta.
        var temporal = $"{ruta}.{Guid.NewGuid():N}.tmp";
        try
        {
            var opciones = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                opciones.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var fichero = new FileStream(temporal, opciones))
                fichero.Write(datos);
            File.Move(temporal, ruta, overwrite: true);
        }
        catch
        {
            File.Delete(temporal);
            throw;
        }
    }

    /// <summary>Devuelve null si no hay copia, está dañada o es de otra API key.</summary>
    public static Instantanea? Leer(string ruta, string apiKey)
    {
        try
        {
            var datos = File.ReadAllBytes(ruta);
            if (datos.Length < Nonce + Tag)
                return null;
            var claro = new byte[datos.Length - Nonce - Tag];
            using (var aes = new AesGcm(Clave(apiKey), Tag))
                aes.Decrypt(datos.AsSpan(0, Nonce), datos.AsSpan(Nonce + Tag), datos.AsSpan(Nonce, Tag), claro, Formato);
            var partes = Encoding.UTF8.GetString(claro).Split('\n', 2);
            return AppConfigCliente.Interpretar(partes[1], partes[0]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    // La API key ya es aleatoria y de 256 bits: no hace falta una derivación lenta.
    private static byte[] Clave(string apiKey) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(apiKey), 32, info: Formato);
}
