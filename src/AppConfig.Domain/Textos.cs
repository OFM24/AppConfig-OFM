using System.Text.RegularExpressions;

namespace AppConfig.Domain;

internal static partial class Textos
{
    public const int SlugMaximo = 50;

    /// <summary>Identificador apto para una URL: minúsculas, números y guiones.</summary>
    public static string Slug(string? texto, string campo)
    {
        var valor = (texto ?? "").Trim().ToLowerInvariant();
        return valor.Length <= SlugMaximo && FormatoSlug().IsMatch(valor)
            ? valor
            : throw new DominioException($"{campo}: usa letras sin acentos, números y guiones (máximo {SlugMaximo} caracteres).");
    }

    public static string Obligatorio(string? texto, int maximo, string campo)
    {
        var valor = (texto ?? "").Trim();
        return valor.Length > 0 && valor.Length <= maximo
            ? valor
            : throw new DominioException($"{campo}: es obligatorio (máximo {maximo} caracteres).");
    }

    public static string? Opcional(string? texto, int maximo, string campo) =>
        string.IsNullOrWhiteSpace(texto) ? null : Obligatorio(texto, maximo, campo);

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex FormatoSlug();
}
