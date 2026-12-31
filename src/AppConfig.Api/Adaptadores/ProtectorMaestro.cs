using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace AppConfig.Api.Adaptadores;

/// <summary>
/// Protege el estado que viaja por el navegador durante el acceso con el SSO. Deriva las claves de la maestra, así que vale entre instancias
/// y durante un despliegue sin compartir nada más.
/// </summary>
public class ProtectorMaestro(byte[] clave) : IDataProtectionProvider, IDataProtector
{
    private const int Nonce = 12,
        Tag = 16;

    public static ProtectorMaestro Crear(string claveMaestraBase64) =>
        new(
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                Convert.FromBase64String(claveMaestraBase64),
                32,
                info: "appconfig-navegador-v1"u8.ToArray()
            )
        );

    public IDataProtector CreateProtector(string proposito) =>
        new ProtectorMaestro(HMACSHA256.HashData(clave, Encoding.UTF8.GetBytes(proposito)));

    public byte[] Protect(byte[] claro)
    {
        var datos = new byte[Nonce + Tag + claro.Length];
        RandomNumberGenerator.Fill(datos.AsSpan(0, Nonce));
        using var aes = new AesGcm(clave, Tag);
        aes.Encrypt(datos.AsSpan(0, Nonce), claro, datos.AsSpan(Nonce + Tag), datos.AsSpan(Nonce, Tag));
        return datos;
    }

    public byte[] Unprotect(byte[] datos)
    {
        if (datos.Length < Nonce + Tag)
            throw new CryptographicException("Dato protegido incompleto.");
        var claro = new byte[datos.Length - Nonce - Tag];
        using var aes = new AesGcm(clave, Tag);
        aes.Decrypt(datos.AsSpan(0, Nonce), datos.AsSpan(Nonce + Tag), datos.AsSpan(Nonce, Tag), claro);
        return claro;
    }
}
