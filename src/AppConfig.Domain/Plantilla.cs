namespace AppConfig.Domain;

/// <summary>Entorno cuyos cambios aprueba otra persona.</summary>
public sealed record EntornoProtegido(Guid Id, string Proyecto, string Nombre);

/// <summary>
/// Personas y entornos protegidos en un momento dado. Sin administradores nadie puede dar permisos, y sin dos editores en un entorno protegido
/// nadie puede aprobar lo que propone el otro.
/// </summary>
public sealed record Plantilla(IReadOnlyList<Usuario> Usuarios, IReadOnlyList<EntornoProtegido> Protegidos)
{
    public const int EditoresMinimo = 2;

    /// <summary>Comprueba que un cambio no deje a nadie sin quien haga falta. Lo que ya estuviera mal no impide otros cambios.</summary>
    public void ComprobarDesde(Plantilla anterior)
    {
        if (Administradores == 0 && anterior.Administradores > 0)
            throw new DominioException("Debe quedar al menos un administrador activo.");
        foreach (var entorno in Protegidos)
        {
            var editores = Editores(entorno);
            if (editores >= EditoresMinimo)
                continue;
            if (!anterior.Protegidos.Any(p => p.Id == entorno.Id))
                throw new DominioException(
                    $"Hacen falta al menos dos personas que puedan editar '{entorno.Nombre}': una propone y otra aprueba."
                );
            if (editores < anterior.Editores(entorno))
                throw new DominioException(
                    $"'{entorno.Proyecto}/{entorno.Nombre}' exige aprobación y se quedaría con menos de dos personas que "
                        + "puedan editarlo. Da antes permiso a otra o deja de exigir aprobación."
                );
        }
    }

    private int Administradores => Usuarios.Count(u => u is { Activo: true, EsAdmin: true });

    private int Editores(EntornoProtegido entorno) => Usuarios.Count(u => u.Activo && u.NivelEn(entorno.Id) == Nivel.Editor);
}
