using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AppConfig.Domain;

/// <summary>Por qué un flag vale lo que vale.</summary>
public enum MotivoFlag
{
    Fijo,
    Desactivado,
    Segmento,
    Porcentaje,
}

public sealed record ResultadoFlag(bool Valor, MotivoFlag Motivo);

/// <summary>Quien tenga en <paramref name="Atributo"/> uno de los <paramref name="Valores"/> recibe el flag.</summary>
public sealed record ReglaSegmento(string Atributo, IReadOnlyList<string> Valores);

/// <summary>
/// Flag que solo reciben algunos: los usuarios de la lista, los que cumplen una regla o un porcentaje del resto.
/// Se guarda como JSON en el valor de la entrada.
/// </summary>
public sealed record Segmentacion(decimal Porcentaje, IReadOnlyList<string> Usuarios, IReadOnlyList<ReglaSegmento> Reglas)
{
    public const int ElementosMaximo = 1000;
    private static readonly JsonSerializerOptions Formato = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Devuelve null si el valor es un interruptor simple.</summary>
    public static Segmentacion? Leer(string valor) => valor is "true" or "false" ? null : Interpretar(valor);

    /// <summary>Valida lo que ha escrito el usuario y lo deja en su forma guardada.</summary>
    internal static string Normalizar(string clave, string valor)
    {
        valor = valor.Trim();
        if (valor.ToLowerInvariant() is "true" or "false")
            return valor.ToLowerInvariant();
        Segmentacion leida;
        try
        {
            leida = Interpretar(valor);
        }
        catch (JsonException)
        {
            throw new DominioException($"'{clave}': un flag es true, false o un objeto con porcentaje, usuarios y reglas.");
        }
        if (leida.Porcentaje is < 0 or > 100)
            throw new DominioException($"'{clave}': el porcentaje debe estar entre 0 y 100.");
        if (leida.Usuarios.Count + leida.Reglas.Sum(r => r?.Valores?.Count ?? 0) > ElementosMaximo)
            throw new DominioException($"'{clave}': admite {ElementosMaximo} usuarios y valores como máximo.");
        if (
            leida.Usuarios.Any(string.IsNullOrWhiteSpace)
            || leida.Reglas.Any(r =>
                r is null || string.IsNullOrWhiteSpace(r.Atributo) || r.Valores is not { Count: > 0 } || r.Valores.Any(v => v is null)
            )
        )
            throw new DominioException($"'{clave}': hay usuarios o reglas incompletos.");
        return JsonSerializer.Serialize(leida, Formato);
    }

    /// <param name="flag">Entra en el reparto para que cada flag elija a usuarios distintos.</param>
    /// <param name="usuario">Identificador estable de quien pregunta. Null: anónimo.</param>
    /// <returns>Null si el resultado depende del porcentaje y falta el usuario.</returns>
    public ResultadoFlag? Evaluar(string flag, string? usuario, IReadOnlyDictionary<string, string> atributos)
    {
        if (usuario is not null && Usuarios.Contains(usuario, StringComparer.Ordinal))
            return new(true, MotivoFlag.Segmento);
        if (Reglas.Any(r => atributos.TryGetValue(r.Atributo, out var valor) && r.Valores.Contains(valor, StringComparer.Ordinal)))
            return new(true, MotivoFlag.Segmento);
        if (Porcentaje is 0 or 100)
            return new(Porcentaje == 100, MotivoFlag.Porcentaje);
        if (string.IsNullOrEmpty(usuario))
            return null;
        return new(Posicion(flag, usuario) < Porcentaje * 100, MotivoFlag.Porcentaje);
    }

    /// <summary>De 0 a 9999 y siempre la misma: al subir el porcentaje nadie pierde lo que ya tenía.</summary>
    private static uint Posicion(string flag, string usuario) =>
        BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes($"{flag.ToLowerInvariant()}/{usuario}"))) % 10_000;

    private static Segmentacion Interpretar(string json)
    {
        var leida = JsonSerializer.Deserialize<Segmentacion>(json, Formato) ?? throw new JsonException();
        return new(leida.Porcentaje, leida.Usuarios ?? [], leida.Reglas ?? []);
    }

    // Las listas no se comparan por contenido en un record; el dominio compara el texto guardado.
}
