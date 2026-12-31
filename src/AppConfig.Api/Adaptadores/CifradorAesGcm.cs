using System.Security.Cryptography;
using System.Text;
using AppConfig.Application.Puertos;
using Microsoft.Extensions.Options;

namespace AppConfig.Api.Adaptadores;

/// <summary>AES-256-GCM con nonce aleatorio. Formato: v1.{id de clave}.{base64(nonce + tag + cifrado)}.</summary>
public class CifradorAesGcm : ICifrador
{
    private const string Formato = "v1";
    private const int Nonce = 12,
        Tag = 16;
    private readonly string _actual;
    private readonly Dictionary<string, byte[]> _claves = [];

    public CifradorAesGcm(IOptions<AppConfigOptions> opciones)
    {
        _actual = Agregar(opciones.Value.ClaveMaestra);
        foreach (var anterior in opciones.Value.ClavesAnteriores.Where(c => c.Length > 0))
            Agregar(anterior);
    }

    public string Cifrar(string texto, Guid entornoId, string clave)
    {
        return Cifrar(texto, entornoId, clave, RandomNumberGenerator.GetBytes(Nonce));
    }

    /// <summary>
    /// El nonce sale del texto cifrado anterior: dos versiones que compartían un secreto lo siguen compartiendo, y no parece que haya cambiado.
    /// Es seguro porque un mismo nonce solo se repite con el mismo contenido.
    /// </summary>
    public string Recifrar(string cifrado, Guid entornoId, string clave) =>
        cifrado.StartsWith($"{Formato}.{_actual}.", StringComparison.Ordinal)
            ? cifrado
            : Cifrar(
                Descifrar(cifrado, entornoId, clave),
                entornoId,
                clave,
                HMACSHA256.HashData(_claves[_actual], Encoding.UTF8.GetBytes("recifrar|" + cifrado)).AsSpan(0, Nonce)
            );

    private string Cifrar(string texto, Guid entornoId, string clave, ReadOnlySpan<byte> nonce)
    {
        var claro = Encoding.UTF8.GetBytes(texto);
        var datos = new byte[Nonce + Tag + claro.Length];
        nonce.CopyTo(datos);
        using var aes = new AesGcm(_claves[_actual], Tag);
        aes.Encrypt(nonce, claro, datos.AsSpan(Nonce + Tag), datos.AsSpan(Nonce, Tag), Asociados(entornoId, clave));
        return $"{Formato}.{_actual}.{Convert.ToBase64String(datos)}";
    }

    public string Descifrar(string cifrado, Guid entornoId, string clave)
    {
        if (cifrado.Split('.') is not [Formato, var id, var base64])
            throw new CryptographicException($"El secreto '{clave}' tiene un formato desconocido.");
        if (!_claves.TryGetValue(id, out var maestra))
            throw new CryptographicException(
                $"El secreto '{clave}' se cifró con la clave maestra {id}, que no está configurada. Añádela a AppConfig:ClavesAnteriores."
            );
        var datos = Convert.FromBase64String(base64);
        var claro = new byte[datos.Length - Nonce - Tag];
        using var aes = new AesGcm(maestra, Tag);
        aes.Decrypt(datos.AsSpan(0, Nonce), datos.AsSpan(Nonce + Tag), datos.AsSpan(Nonce, Tag), claro, Asociados(entornoId, clave));
        return Encoding.UTF8.GetString(claro);
    }

    // Cambiarlo invalidaría los secretos guardados.
    private static byte[] Asociados(Guid entornoId, string clave) => Encoding.UTF8.GetBytes($"{entornoId:N}|{clave.ToLowerInvariant()}");

    private string Agregar(string base64)
    {
        var bytes = new byte[33];
        if (!Convert.TryFromBase64String(base64, bytes, out var longitud) || longitud != 32)
            throw new InvalidOperationException(
                "Las claves maestras deben ser 32 bytes en base64. Genera una con: openssl rand -base64 32"
            );
        var clave = bytes[..32];
        // Identifica la clave sin revelar nada útil de ella: son 256 bits aleatorios.
        var id = Convert.ToHexStringLower(SHA256.HashData(clave))[..8];
        _claves[id] = clave;
        return id;
    }
}
