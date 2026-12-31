using System.Security.Cryptography;
using AppConfig.Api;
using AppConfig.Api.Adaptadores;
using Microsoft.Extensions.Options;

namespace AppConfig.Tests;

public class CifradorTests
{
    private static readonly Guid Entorno = Guid.NewGuid();

    private static string NuevaClave() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static CifradorAesGcm Crear(string clave, params string[] anteriores) =>
        new(Options.Create(new AppConfigOptions { ClaveMaestra = clave, ClavesAnteriores = [.. anteriores] }));

    [Fact]
    public void Recupera_el_texto_y_nunca_cifra_igual_dos_veces()
    {
        var cifrador = Crear(NuevaClave());
        var (uno, otro) = (
            cifrador.Cifrar("contraseña €", Entorno, "Db:Password"),
            cifrador.Cifrar("contraseña €", Entorno, "Db:Password")
        );
        Assert.NotEqual(uno, otro);
        Assert.Equal("contraseña €", cifrador.Descifrar(uno, Entorno, "db:password"));
    }

    [Fact]
    public void Un_secreto_movido_o_manipulado_no_se_descifra()
    {
        var cifrador = Crear(NuevaClave());
        var cifrado = cifrador.Cifrar("x", Entorno, "a");
        Assert.ThrowsAny<CryptographicException>(() => cifrador.Descifrar(cifrado, Guid.NewGuid(), "a"));
        Assert.ThrowsAny<CryptographicException>(() => cifrador.Descifrar(cifrado, Entorno, "b"));
        var partes = cifrado.Split('.');
        var datos = Convert.FromBase64String(partes[2]);
        datos[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() =>
            cifrador.Descifrar($"{partes[0]}.{partes[1]}.{Convert.ToBase64String(datos)}", Entorno, "a")
        );
    }

    [Fact]
    public void Al_cambiar_la_clave_maestra_se_sigue_leyendo_lo_anterior()
    {
        var (vieja, nueva) = (NuevaClave(), NuevaClave());
        var cifrado = Crear(vieja).Cifrar("x", Entorno, "a");
        Assert.Equal("x", Crear(nueva, vieja).Descifrar(cifrado, Entorno, "a"));
        Assert.Contains(
            "ClavesAnteriores",
            Assert.ThrowsAny<CryptographicException>(() => Crear(nueva).Descifrar(cifrado, Entorno, "a")).Message
        );
    }

    [Fact]
    public void Recifrar_usa_la_clave_nueva_y_da_siempre_lo_mismo()
    {
        var (vieja, nueva) = (NuevaClave(), NuevaClave());
        var antes = Crear(vieja).Cifrar("x", Entorno, "a");
        var despues = Crear(nueva, vieja).Recifrar(antes, Entorno, "a");
        Assert.Equal(despues, Crear(nueva, vieja).Recifrar(antes, Entorno, "a"));
        Assert.Equal("x", Crear(nueva).Descifrar(despues, Entorno, "a"));
        Assert.Equal(despues, Crear(nueva).Recifrar(despues, Entorno, "a"));
    }

    [Theory]
    [InlineData("corta")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==")]
    public void Rechaza_claves_maestras_que_no_son_de_256_bits(string clave) =>
        Assert.Throws<InvalidOperationException>(() => Crear(clave));
}
