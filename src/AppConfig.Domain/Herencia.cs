namespace AppConfig.Domain;

/// <summary>Valor vigente en un entorno y de dónde sale. Si es de tipo <see cref="TipoEntrada.Excluida"/>, la aplicación no recibe la clave.</summary>
/// <param name="Origen">Entorno que lo define; hace falta para descifrar los secretos.</param>
/// <param name="ValorBase">Entrada de la base a la que sustituye, si la hay.</param>
public sealed record EntradaEfectiva(Entrada Entrada, Guid Origen, bool Heredada, Entrada? ValorBase);

/// <summary>Cada entorno parte de la configuración base y solo define lo que cambia.</summary>
public static class Herencia
{
    /// <param name="propia">Null si se consulta la propia base.</param>
    public static IReadOnlyList<EntradaEfectiva> Resolver(Configuracion configuracionBase, Configuracion? propia)
    {
        if (propia is null)
            return configuracionBase.Entradas.Select(e => new EntradaEfectiva(e, configuracionBase.EntornoId, false, null)).ToList();
        var efectivas = configuracionBase.Entradas.ToDictionary(
            e => e.Clave,
            e => new EntradaEfectiva(e, configuracionBase.EntornoId, true, null),
            Entrada.Comparador
        );
        foreach (var entrada in propia.Entradas)
            efectivas[entrada.Clave] = new EntradaEfectiva(
                entrada,
                propia.EntornoId,
                false,
                efectivas.GetValueOrDefault(entrada.Clave)?.Entrada
            );
        return efectivas.Values.OrderBy(e => e.Entrada.Clave, Entrada.Comparador).ToList();
    }

    /// <summary>
    /// Una clave tiene el mismo tipo en la base y donde se sobrescribe. Así un secreto no puede acabar en texto plano en otro
    /// entorno, ni una aplicación recibir un número en dev y un objeto en prod.
    /// </summary>
    public static void ComprobarTipos(Configuracion configuracionBase, IEnumerable<Configuracion> hijas)
    {
        if (configuracionBase.Entradas.Any(e => e.Tipo == TipoEntrada.Excluida))
            throw new DominioException("En la base no se puede excluir una clave: quítala.");
        var tipos = configuracionBase.Entradas.ToDictionary(e => e.Clave, e => e.Tipo, Entrada.Comparador);
        foreach (var entrada in hijas.SelectMany(h => h.Entradas))
            if (entrada.Tipo != TipoEntrada.Excluida && tipos.TryGetValue(entrada.Clave, out var tipo) && tipo != entrada.Tipo)
                throw new DominioException(
                    $"'{entrada.Clave}' es {tipo} en la base y {entrada.Tipo} en un entorno que la sobrescribe: deben coincidir."
                );
    }
}
