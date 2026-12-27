using System.Runtime.CompilerServices;
using System.Xml.Linq;
using AppConfig.Application;
using AppConfig.Domain;

namespace AppConfig.Tests;

public class ArquitecturaTests
{
    [Fact]
    public void El_dominio_no_depende_de_nada()
    {
        Assert.All(typeof(Proyecto).Assembly.GetReferencedAssemblies(), a => Assert.StartsWith("System.", a.Name));
        // Una referencia sin usar no aparece en el ensamblado: se mira también el proyecto.
        var proyecto = XDocument.Load(Path.Combine(Path.GetDirectoryName(Ruta())!, "..", "..", "src", "AppConfig.Domain", "AppConfig.Domain.csproj"));
        Assert.DoesNotContain(proyecto.Descendants(), e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "FrameworkReference");
    }

    [Fact]
    public void Los_casos_de_uso_solo_dependen_del_dominio_y_de_abstracciones()
    {
        string[] permitidas = ["AppConfig.Domain", "Microsoft.Extensions.DependencyInjection.Abstractions"];
        Assert.All(typeof(GestionConfiguracion).Assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(r => !r.StartsWith("System.")), r => Assert.Contains(r, permitidas));
    }

    [Fact]
    public void El_estado_de_las_entidades_no_se_puede_cambiar_desde_fuera()
    {
        var abiertas = typeof(Proyecto).Assembly.GetExportedTypes().SelectMany(t => t.GetProperties())
            .Where(p => p.SetMethod is { IsPublic: true } set && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) && p.DeclaringType!.Assembly == typeof(Proyecto).Assembly)
            .Select(p => $"{p.DeclaringType!.Name}.{p.Name}");
        Assert.Empty(abiertas);
    }

    private static string Ruta([CallerFilePath] string ruta = "") => ruta;
}
