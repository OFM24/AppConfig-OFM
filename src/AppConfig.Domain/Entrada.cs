using System.Text.Json;
using System.Text.RegularExpressions;

namespace AppConfig.Domain;

public enum TipoEntrada
{
    Texto = 1,
    Numero = 2,
    Json = 3,

    /// <summary>Interruptor de funcionalidad: true, false o una <see cref="Segmentacion"/>.</summary>
    Flag = 4,

    /// <summary>Su valor solo existe cifrado fuera de la memoria.</summary>
    Secreto = 5,

    /// <summary>El entorno no quiere la clave que hereda: la aplicación no la recibe.</summary>
    Excluida = 6,
}

/// <summary>Par clave-valor inmutable. En los secretos, <see cref="Valor"/> es el texto cifrado.</summary>
public sealed partial record Entrada
{
    public const int ClaveMaxima = 200;
    public const int ValorMaximo = 32 * 1024;

    /// <summary>Como en .NET, "Smtp:Host" y "smtp:host" son la misma clave.</summary>
    public static readonly StringComparer Comparador = StringComparer.OrdinalIgnoreCase;

    public string Clave { get; }
    public TipoEntrada Tipo { get; }
    public string Valor { get; }

    private Entrada(string clave, TipoEntrada tipo, string valor) => (Clave, Tipo, Valor) = (clave, tipo, valor);

    /// <param name="cifrar">Recibe la clave y el valor en claro de un secreto y devuelve el texto cifrado.</param>
    public static Entrada Crear(string? clave, TipoEntrada tipo, string? valor, Func<string, string, string> cifrar)
    {
        clave = ValidarClave(clave);
        if (valor is null)
            throw new DominioException($"'{clave}': falta el valor.");
        if (valor.Length > ValorMaximo)
            throw new DominioException($"'{clave}': el valor supera los {ValorMaximo} caracteres.");
        return new(
            clave,
            tipo,
            tipo switch
            {
                TipoEntrada.Texto => valor,
                TipoEntrada.Numero => ValidarJson(clave, valor, "un número", JsonValueKind.Number),
                TipoEntrada.Json => ValidarJson(clave, valor, "un objeto o una lista JSON", JsonValueKind.Object, JsonValueKind.Array),
                TipoEntrada.Flag => Segmentacion.Normalizar(clave, valor),
                TipoEntrada.Secreto => valor.Length > 0
                    ? cifrar(clave, valor)
                    : throw new DominioException($"'{clave}': un secreto no puede estar vacío."),
                _ => throw new DominioException($"'{clave}': tipo desconocido."),
            }
        );
    }

    /// <summary>Marca que un entorno pone sobre una clave heredada para no recibirla.</summary>
    public static Entrada Excluir(string? clave) => new(ValidarClave(clave), TipoEntrada.Excluida, "null");

    /// <summary>El mismo secreto con otro cifrado. Las demás entradas no cambian.</summary>
    /// <param name="recifrar">Recibe la clave y el texto cifrado.</param>
    public Entrada Recifrar(Func<string, string, string> recifrar) =>
        Tipo == TipoEntrada.Secreto ? new(Clave, Tipo, recifrar(Clave, Valor)) : this;

    /// <summary>Recupera una entrada guardada sin validarla: endurecer una regla no debe impedir leer versiones antiguas.</summary>
    public static Entrada Restaurar(string clave, TipoEntrada tipo, string valor) => new(clave, tipo, valor);

    public static string ValidarClave(string? clave)
    {
        clave = (clave ?? "").Trim();
        return clave.Length <= ClaveMaxima && FormatoClave().IsMatch(clave)
            ? clave
            : throw new DominioException(
                $"La clave '{(clave.Length > 50 ? clave[..50] + "…" : clave)}' no es válida: usa letras, números y . _ : - (máximo {ClaveMaxima} caracteres)."
            );
    }

    /// <summary>Evita que un secreto acabe en un log al escribir el objeto.</summary>
    public override string ToString() => $"{Clave} ({Tipo})";

    private static string ValidarJson(string clave, string valor, string esperado, params JsonValueKind[] tipos)
    {
        try
        {
            using var json = JsonDocument.Parse(valor);
            if (tipos.Contains(json.RootElement.ValueKind))
                return valor.Trim();
        }
        catch (JsonException) { }
        throw new DominioException($"'{clave}': el valor debe ser {esperado}.");
    }

    // Los separadores van siempre entre dos caracteres normales; "::" crearía una sección sin nombre.
    [GeneratedRegex(@"\A[A-Za-z0-9_]+([.:\-][A-Za-z0-9_]+)*\z")]
    private static partial Regex FormatoClave();
}

/// <summary>Cambio sobre una clave: la define o, con <see cref="Entrada"/> nula, la quita.</summary>
public sealed record Cambio(string Clave, Entrada? Entrada)
{
    public static Cambio Definir(Entrada entrada) => new(entrada.Clave, entrada);

    public static Cambio Excluir(string clave) => Definir(Entrada.Excluir(clave));

    public static Cambio Quitar(string clave) => new(Entrada.ValidarClave(clave), null);
}
