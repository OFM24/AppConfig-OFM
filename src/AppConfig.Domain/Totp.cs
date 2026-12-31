using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AppConfig.Domain;

/// <summary>Códigos de un solo uso por tiempo (RFC 6238), compatibles con cualquier aplicación de autenticación.</summary>
public static class Totp
{
    private const string Alfabeto = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int Segundos = 30;

    /// <summary>160 bits en base32.</summary>
    public static string NuevoSecreto() => string.Concat(RandomNumberGenerator.GetBytes(32).Select(b => Alfabeto[b & 31]));

    public static string Codigo(string secreto, DateTime ahoraUtc) => Calcular(Bytes(secreto), Paso(ahoraUtc));

    /// <summary>Paso de tiempo al que corresponde el código, o null si no vale. Admite un paso de desfase del reloj.</summary>
    /// <param name="ultimoPaso">Los códigos de ese paso y los anteriores ya no sirven.</param>
    public static long? Verificar(string secreto, string codigo, long? ultimoPaso, DateTime ahoraUtc)
    {
        var (clave, actual) = (Bytes(secreto), Paso(ahoraUtc));
        long? valido = null;
        for (var paso = actual - 1; paso <= actual + 1; paso++)
            if (
                CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Calcular(clave, paso)), Encoding.UTF8.GetBytes(codigo))
                && !(paso <= ultimoPaso)
            )
                valido = paso;
        return valido;
    }

    private static long Paso(DateTime utc) => new DateTimeOffset(utc).ToUnixTimeSeconds() / Segundos;

    private static string Calcular(byte[] clave, long paso)
    {
        Span<byte> contador = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(contador, paso);
#pragma warning disable CA5350 // El estándar usa SHA-1, que en un HMAC sigue siendo seguro.
        var hash = HMACSHA1.HashData(clave, contador);
#pragma warning restore CA5350
        var valor = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xf)) & 0x7fffffff;
        return (valor % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static byte[] Bytes(string base32)
    {
        var salida = new byte[base32.Length * 5 / 8];
        for (int i = 0, bits = 0, acumulado = 0, n = 0; i < base32.Length; i++)
        {
            acumulado = (acumulado << 5 | Alfabeto.IndexOf(base32[i])) & 0xfff;
            if ((bits += 5) < 8)
                continue;
            bits -= 8;
            salida[n++] = (byte)(acumulado >> bits);
        }
        return salida;
    }
}
