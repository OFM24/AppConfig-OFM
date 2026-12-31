using System.Linq.Expressions;
using System.Text.Json;
using AppConfig.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AppConfig.MySql.Context;

/// <summary>
/// Listas que se guardan como JSON en una columna. Cada una tiene su propio registro, independiente del dominio: un cambio de nombre allí no
/// puede dejar sin leer lo que ya hay guardado.
/// </summary>
internal static class Almacenamiento
{
    private sealed record EntradaGuardada(string Clave, TipoEntrada Tipo, string Valor);

    private sealed record CambioGuardado(string Clave, EntradaGuardada? Entrada);

    private sealed record ReglaGuardada(
        string Clave,
        bool Obligatoria,
        decimal? Minimo,
        decimal? Maximo,
        IReadOnlyList<string>? Valores,
        string? Esquema
    );

    public static void ComoJson(this PropertyBuilder<IReadOnlyList<Entrada>> propiedad) =>
        ComoJson(propiedad, v => Escribir(v), v => LeerEntradas(v));

    public static void ComoJson(this PropertyBuilder<IReadOnlyList<Cambio>> propiedad) =>
        ComoJson(propiedad, v => Escribir(v), v => LeerCambios(v));

    public static void ComoJson(this PropertyBuilder<IReadOnlyList<Regla>> propiedad) =>
        ComoJson(propiedad, v => Escribir(v), v => LeerReglas(v));

    private static void ComoJson<T>(
        PropertyBuilder<IReadOnlyList<T>> propiedad,
        Expression<Func<IReadOnlyList<T>, string>> escribir,
        Expression<Func<string, IReadOnlyList<T>>> leer
    )
    {
        // Las listas no se modifican: no hace falta copiarlas para saber si han cambiado.
        var comparador = new ValueComparer<IReadOnlyList<T>>((a, b) => a!.SequenceEqual(b!), v => v.Count, v => v);
        propiedad.HasColumnType("longtext").HasConversion(new ValueConverter<IReadOnlyList<T>, string>(escribir, leer), comparador);
    }

    private static string Escribir(IReadOnlyList<Entrada> entradas) => JsonSerializer.Serialize(entradas.Select(Guardar));

    private static string Escribir(IReadOnlyList<Cambio> cambios) =>
        JsonSerializer.Serialize(cambios.Select(c => new CambioGuardado(c.Clave, c.Entrada is null ? null : Guardar(c.Entrada))));

    private static string Escribir(IReadOnlyList<Regla> reglas) =>
        JsonSerializer.Serialize(reglas.Select(r => new ReglaGuardada(r.Clave, r.Obligatoria, r.Minimo, r.Maximo, r.Valores, r.Esquema)));

    private static IReadOnlyList<Entrada> LeerEntradas(string json) => Leer<EntradaGuardada>(json).Select(Restaurar).ToList();

    private static IReadOnlyList<Cambio> LeerCambios(string json) =>
        Leer<CambioGuardado>(json).Select(c => new Cambio(c.Clave, c.Entrada is null ? null : Restaurar(c.Entrada))).ToList();

    private static IReadOnlyList<Regla> LeerReglas(string json) =>
        Leer<ReglaGuardada>(json).Select(r => new Regla(r.Clave, r.Obligatoria, r.Minimo, r.Maximo, r.Valores, r.Esquema)).ToList();

    private static List<T> Leer<T>(string json) => JsonSerializer.Deserialize<List<T>>(json)!;

    private static EntradaGuardada Guardar(Entrada e) => new(e.Clave, e.Tipo, e.Valor);

    private static Entrada Restaurar(EntradaGuardada e) => Entrada.Restaurar(e.Clave, e.Tipo, e.Valor);
}
