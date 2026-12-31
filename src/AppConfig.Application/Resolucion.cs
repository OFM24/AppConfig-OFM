using System.Security.Cryptography;
using AppConfig.Application.Puertos;
using AppConfig.Domain;

namespace AppConfig.Application;

/// <summary>Convierte lo guardado en lo que recibe la aplicación: aplica la herencia, descifra y resuelve las referencias.</summary>
internal static class Resolucion
{
    /// <param name="tolerante">Con true, un secreto que no se puede descifrar queda a null en lugar de fallar. Así se puede publicar uno que lo sustituya.</param>
    public static (IReadOnlyDictionary<string, (TipoEntrada Tipo, string? Valor)> Valores, IReadOnlyList<string> Problemas) Resolver(
        Configuracion configuracionBase,
        Configuracion? propia,
        ICifrador cifrador,
        bool tolerante = false
    )
    {
        var efectivas = Herencia
            .Resolver(configuracionBase, propia)
            .Where(e => e.Entrada.Tipo != TipoEntrada.Excluida)
            .ToDictionary(e => e.Entrada.Clave, e => (e.Entrada.Tipo, Valor: EnClaro(e, cifrador, tolerante)), Entrada.Comparador);
        var (valores, problemas) = Referencias.Resolver(efectivas);
        return (efectivas.ToDictionary(e => e.Key, e => (e.Value.Tipo, valores[e.Key]), Entrada.Comparador), problemas);
    }

    public static string? EnClaro(EntradaEfectiva efectiva, ICifrador cifrador, bool tolerante = false)
    {
        if (efectiva.Entrada.Tipo != TipoEntrada.Secreto)
            return efectiva.Entrada.Valor;
        try
        {
            return cifrador.Descifrar(efectiva.Entrada.Valor, efectiva.Origen, efectiva.Entrada.Clave);
        }
        catch (CryptographicException) when (tolerante)
        {
            return null;
        }
    }
}
