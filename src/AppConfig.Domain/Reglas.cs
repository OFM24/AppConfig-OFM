using System.Globalization;

namespace AppConfig.Domain;

/// <summary>Lo que debe cumplir el valor de una clave en todos los entornos de un proyecto.</summary>
/// <param name="Obligatoria">Todo entorno debe tenerla, propia o heredada.</param>
/// <param name="Valores">Los únicos admitidos. Vacío: cualquiera.</param>
/// <param name="Esquema">Esquema JSON, para las claves de tipo JSON.</param>
public sealed record Regla(
    string Clave,
    bool Obligatoria = false,
    decimal? Minimo = null,
    decimal? Maximo = null,
    IReadOnlyList<string>? Valores = null,
    string? Esquema = null
);

/// <summary>Reglas de un proyecto. Se cambian todas juntas.</summary>
public class ReglasProyecto
{
    public const int Maximo = 500;
    public const int EsquemaMaximo = 32 * 1024;

    private ReglasProyecto() { }

    public ReglasProyecto(Guid proyectoId) => ProyectoId = proyectoId;

    public Guid ProyectoId { get; private set; }
    public int Version { get; private set; }
    public IReadOnlyList<Regla> Reglas { get; private set; } = [];

    public void Cambiar(IReadOnlyCollection<Regla> reglas, int versionEsperada)
    {
        if (versionEsperada != Version)
            throw new ConflictoException("Otra persona ha cambiado las reglas. Recarga y vuelve a intentarlo.");
        if (reglas.Count > Maximo)
            throw new DominioException($"Un proyecto admite {Maximo} reglas como máximo.");
        var validas = reglas.Select(Validar).OrderBy(r => r.Clave, Entrada.Comparador).ToList();
        if (validas.GroupBy(r => r.Clave, Entrada.Comparador).FirstOrDefault(g => g.Count() > 1) is { } repetida)
            throw new DominioException($"Hay más de una regla para '{repetida.Key}'.");
        (Reglas, Version) = (validas, Version + 1);
    }

    private static Regla Validar(Regla? regla)
    {
        if (regla is null)
            throw new DominioException("La lista de reglas contiene elementos vacíos.");
        var clave = Entrada.ValidarClave(regla.Clave);
        if (regla.Minimo > regla.Maximo)
            throw new DominioException($"'{clave}': el mínimo es mayor que el máximo.");
        if (regla.Esquema?.Length > EsquemaMaximo)
            throw new DominioException($"'{clave}': el esquema supera los {EsquemaMaximo} caracteres.");
        return regla with
        {
            Clave = clave,
            Valores = regla.Valores is { Count: > 0 } ? regla.Valores : null,
            Esquema = string.IsNullOrWhiteSpace(regla.Esquema) ? null : regla.Esquema.Trim(),
        };
    }

    /// <summary>Qué incumple una configuración. Los mensajes nunca incluyen el valor: puede ser un secreto.</summary>
    /// <param name="valores">Valores finales, con las referencias resueltas. Null si no se ha podido descifrar.</param>
    /// <param name="cumpleEsquema">Recibe el valor y el esquema.</param>
    public IEnumerable<string> Incumplimientos(
        IReadOnlyDictionary<string, (TipoEntrada Tipo, string? Valor)> valores,
        bool exigirObligatorias,
        Func<string, string, bool> cumpleEsquema
    )
    {
        foreach (var regla in Reglas)
        {
            if (!valores.TryGetValue(regla.Clave, out var entrada))
            {
                if (regla.Obligatoria && exigirObligatorias)
                    yield return $"'{regla.Clave}' es obligatoria.";
                continue;
            }
            if (entrada.Valor is not { } valor)
                continue;
            if ((regla.Minimo ?? regla.Maximo) is not null)
            {
                if (!decimal.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out var numero))
                    yield return $"'{regla.Clave}' debe ser un número.";
                else if (numero < regla.Minimo || numero > regla.Maximo)
                    yield return $"'{regla.Clave}' debe estar {Rango(regla)}.";
            }
            if (regla.Valores is { } admitidos && !admitidos.Contains(valor, StringComparer.Ordinal))
                yield return $"'{regla.Clave}' solo admite: {string.Join(", ", admitidos)}.";
            if (regla.Esquema is { } esquema && (entrada.Tipo != TipoEntrada.Json || !cumpleEsquema(valor, esquema)))
                yield return $"'{regla.Clave}' no cumple su esquema JSON.";
        }
    }

    private static string Rango(Regla r) =>
        FormattableString.Invariant(
            r switch
            {
                { Minimo: { } min, Maximo: { } max } => (FormattableString)$"entre {min} y {max}",
                { Minimo: { } min } => $"por encima de {min}, o ser igual",
                _ => $"por debajo de {r.Maximo}, o ser igual",
            }
        );
}
