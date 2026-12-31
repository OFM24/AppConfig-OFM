using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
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
        var proyecto = XDocument.Load(
            Path.Combine(Path.GetDirectoryName(Ruta())!, "..", "..", "src", "AppConfig.Domain", "AppConfig.Domain.csproj")
        );
        Assert.DoesNotContain(proyecto.Descendants(), e =>
            e.Name.LocalName is "PackageReference" or "ProjectReference" or "FrameworkReference"
        );
    }

    [Fact]
    public void Los_casos_de_uso_solo_dependen_del_dominio_y_de_abstracciones()
    {
        string[] permitidas = ["AppConfig.Domain", "Microsoft.Extensions.DependencyInjection.Abstractions"];
        Assert.All(
            typeof(GestionConfiguracion).Assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(r => !r.StartsWith("System.")),
            r => Assert.Contains(r, permitidas)
        );
    }

    [Fact]
    public void El_estado_de_las_entidades_no_se_puede_cambiar_desde_fuera()
    {
        var abiertas = typeof(Proyecto)
            .Assembly.GetExportedTypes()
            .SelectMany(t => t.GetProperties())
            .Where(p =>
                p.SetMethod is { IsPublic: true } set
                && !set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit))
                && p.DeclaringType!.Assembly == typeof(Proyecto).Assembly
            )
            .Select(p => $"{p.DeclaringType!.Name}.{p.Name}");
        Assert.Empty(abiertas);
    }

    /// <summary>
    /// La entrada web llama a los casos de uso, que son los que comprueban los permisos. Se mira el código y no el ensamblado, para ver también lo
    /// que se pide con GetRequiredService.
    /// </summary>
    [Fact]
    public void La_entrada_web_solo_usa_los_puertos_que_implementa_y_nunca_un_repositorio()
    {
        // Program.cs no se mira: es donde se une cada puerto con su adaptador.
        string[] admitidos =
        [
            "Adaptadores/CifradorAesGcm.cs: ICifrador",
            "Adaptadores/EsquemasJson.cs: IEsquemasJson",
            "Adaptadores/HasherPassword.cs: IHasherPassword",
            "Adaptadores/NotificadorCambios.cs: INotificadorCambios",
            "Adaptadores/OrigenPeticion.cs: IOrigenPeticion",
            // La conexión SSE dura horas y solo espera avisos: lo que lee y los permisos siguen pasando por un caso de uso.
            "Endpoints/ConsumoEndpoints.cs: INotificadorCambios",
        ];
        Type[] capas = [typeof(Proyecto), typeof(GestionConfiguracion)];
        var puertos = capas.SelectMany(t => t.Assembly.GetExportedTypes()).Where(t => t.IsInterface).Select(t => t.Name).ToList();
        Assert.Contains("IUsuarioRepository", puertos);

        var api = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Ruta())!, "..", "..", "src", "AppConfig.Api"));
        var usos = Directory
            .EnumerateFiles(api, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Nombre: Path.GetRelativePath(api, f).Replace('\\', '/'), Codigo: File.ReadAllText(f)))
            .Where(f => f.Nombre != "Program.cs" && !f.Nombre.StartsWith("bin/") && !f.Nombre.StartsWith("obj/"))
            .SelectMany(f =>
                puertos
                    .Append("AppConfig.MySql")
                    .Where(p => Regex.IsMatch(f.Codigo, $@"\b{Regex.Escape(p)}\b"))
                    .Select(p => $"{f.Nombre}: {p}")
            );

        // Iguales, y no solo incluidos: una excepción que ya no hace falta también se quita.
        Assert.Equal(admitidos.Order(StringComparer.Ordinal), usos.Order(StringComparer.Ordinal));
    }

    private static string Ruta([CallerFilePath] string ruta = "") => ruta;
}
