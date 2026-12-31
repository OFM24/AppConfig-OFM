using System.Text;
using System.Text.RegularExpressions;

namespace AppConfig.Domain;

/// <summary>
/// Referencias a otras claves del mismo entorno dentro de un texto o un secreto: <c>Server=${Db:Host}</c>. <c>$${x}</c> escribe <c>${x}</c> tal cual.
/// </summary>
public static partial class Referencias
{
    public const int ResultadoMaximo = 64 * 1024;

    /// <summary>Sustituye las referencias. Las que no se pueden resolver se dejan escritas y se devuelven como problema, sin mostrar ningún valor.</summary>
    /// <param name="valores">Valores ya descifrados. Null si no se ha podido descifrar.</param>
    public static (IReadOnlyDictionary<string, string?> Valores, IReadOnlyList<string> Problemas) Resolver(
        IReadOnlyDictionary<string, (TipoEntrada Tipo, string? Valor)> valores
    )
    {
        var resueltos = new Dictionary<string, string?>(Entrada.Comparador);
        var abiertas = new HashSet<string>(Entrada.Comparador);
        var problemas = new List<string>();
        foreach (var clave in valores.Keys)
            Valor(clave);
        return (resueltos, problemas);

        string? Valor(string clave)
        {
            if (resueltos.TryGetValue(clave, out var hecho))
                return hecho;
            var (tipo, valor) = valores[clave];
            if (valor is null || tipo is not (TipoEntrada.Texto or TipoEntrada.Secreto) || !valor.Contains("${", StringComparison.Ordinal))
                return resueltos[clave] = valor;
            abiertas.Add(clave);
            var texto = new StringBuilder();
            var posicion = 0;
            foreach (Match m in Formato().Matches(valor))
            {
                texto.Append(valor, posicion, m.Index - posicion);
                posicion = m.Index + m.Length;
                var destino = m.Groups[2].Value;
                if (m.Groups[1].Length > 0)
                    texto.Append(m.Value, 1, m.Length - 1);
                else if (!valores.ContainsKey(destino))
                    Dejar(m, $"'{clave}' usa ${{{destino}}}, que no existe. Para escribirlo tal cual, pon $${{{destino}}}.");
                else if (abiertas.Contains(destino))
                    Dejar(m, $"'{clave}' y '{destino}' se refieren la una a la otra.");
                else
                    texto.Append(Valor(destino) ?? m.Value);
                if (texto.Length <= ResultadoMaximo)
                    continue;
                problemas.Add($"'{clave}': con sus referencias supera los {ResultadoMaximo} caracteres.");
                abiertas.Remove(clave);
                return resueltos[clave] = valor;
            }
            texto.Append(valor, posicion, valor.Length - posicion);
            abiertas.Remove(clave);
            return resueltos[clave] = texto.ToString();

            void Dejar(Match m, string problema)
            {
                texto.Append(m.Value);
                problemas.Add(problema);
            }
        }
    }

    // Lo que no tenga forma de clave no es una referencia: se deja como está.
    [GeneratedRegex(@"(\$?)\$\{([A-Za-z0-9_]+(?:[.:\-][A-Za-z0-9_]+)*)\}")]
    private static partial Regex Formato();
}
