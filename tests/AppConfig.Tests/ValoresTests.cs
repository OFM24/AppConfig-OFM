using AppConfig.Api.Adaptadores;
using AppConfig.Domain;

namespace AppConfig.Tests;

public class ValoresTests
{
    private static readonly Dictionary<string, string> Nada = [];
    private static readonly DateTime Ahora = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static (IReadOnlyDictionary<string, string?> Valores, IReadOnlyList<string> Problemas) Resolver(
        params (string Clave, string? Valor)[] valores
    ) => Referencias.Resolver(valores.ToDictionary(v => v.Clave, v => (TipoEntrada.Texto, v.Valor), Entrada.Comparador));

    [Fact]
    public void Las_referencias_se_encadenan_y_se_pueden_escapar()
    {
        var (valores, problemas) = Resolver(
            ("Host", "db"),
            ("Cadena", "Server=${host};Port=${Puerto}"),
            ("Puerto", "3306"),
            ("Todo", "<${Cadena}>"),
            ("Literal", "$${Host} ${con espacios} $5")
        );
        Assert.Empty(problemas);
        Assert.Equal("<Server=db;Port=3306>", valores["Todo"]);
        Assert.Equal("${Host} ${con espacios} $5", valores["Literal"]);
    }

    [Fact]
    public void Una_referencia_rota_o_circular_se_avisa_y_se_deja_escrita()
    {
        var (valores, problemas) = Resolver(
            ("A", "${B}"),
            ("B", "${A}"),
            ("C", "${NoExiste}"),
            ("D", "${D}"),
            ("Secreto", null),
            ("E", "${Secreto}")
        );
        Assert.Equal("${NoExiste}", valores["C"]);
        Assert.Equal("${Secreto}", valores["E"]);
        Assert.Equal(3, problemas.Count);
    }

    [Fact]
    public void Las_referencias_no_pueden_crecer_sin_limite()
    {
        var valores = new List<(string, string?)> { ("K0", new string('x', 1000)) };
        for (var i = 1; i < 30; i++)
            valores.Add(($"K{i}", string.Concat(Enumerable.Repeat($"${{K{i - 1}}}", 10))));
        var (resueltos, problemas) = Resolver([.. valores]);
        Assert.NotEmpty(problemas);
        Assert.All(resueltos.Values, v => Assert.True(v!.Length <= Referencias.ResultadoMaximo));
    }

    private static List<string> Incumple(Regla regla, TipoEntrada tipo, string? valor)
    {
        var reglas = new ReglasProyecto(Guid.NewGuid());
        reglas.Cambiar([regla], 0);
        var valores = new Dictionary<string, (TipoEntrada, string?)>(Entrada.Comparador);
        if (valor is not null)
            valores["clave"] = (tipo, valor);
        return reglas.Incumplimientos(valores, true, new EsquemasJson().Cumple).ToList();
    }

    [Theory]
    [InlineData("5", true)]
    [InlineData("10", true)]
    [InlineData("1e1", true)]
    [InlineData("4.99", false)]
    [InlineData("11", false)]
    public void Regla_de_rango(string valor, bool cumple) =>
        Assert.Equal(cumple, Incumple(new("Clave", Minimo: 5, Maximo: 10), TipoEntrada.Numero, valor).Count == 0);

    [Fact]
    public void Reglas_de_obligatoria_valores_y_esquema()
    {
        const string esquema = """{"type":"array","items":{"type":"string"}}""";
        Assert.Single(Incumple(new("Clave", Obligatoria: true), TipoEntrada.Texto, null));
        Assert.Empty(Incumple(new("Clave", Valores: ["info", "debug"]), TipoEntrada.Texto, "info"));
        var mensaje = Assert.Single(Incumple(new("Clave", Valores: ["info", "debug"]), TipoEntrada.Secreto, "valor-secreto"));
        Assert.DoesNotContain("valor-secreto", mensaje);
        Assert.Empty(Incumple(new("Clave", Esquema: esquema), TipoEntrada.Json, "[\"a\"]"));
        Assert.Single(Incumple(new("Clave", Esquema: esquema), TipoEntrada.Json, "[1]"));
    }

    [Theory]
    [InlineData("{\"type\":\"inventado\"}", false)]
    [InlineData("no es json", false)]
    [InlineData("{\"$id\":\"https://x/y\",\"type\":\"object\"}", true)]
    [InlineData("{\"$ref\":\"http://127.0.0.1:1/externo\"}", false)]
    public void Comprueba_el_propio_esquema(string esquema, bool valido)
    {
        var esquemas = new EsquemasJson();
        for (var i = 0; i < 2; i++) // Dos veces: el segundo no choca con el $id del primero.
            if (valido)
                esquemas.Comprobar(esquema);
            else
                Assert.Throws<DominioException>(() => esquemas.Comprobar(esquema));
    }

    private static string Flag(string valor) => Entrada.Crear("f", TipoEntrada.Flag, valor, (_, v) => v).Valor;

    [Theory]
    [InlineData("{\"porcentaje\":101}")]
    [InlineData("{\"porcentaje\":-1}")]
    [InlineData("{\"porcentage\":10}")]
    [InlineData("{\"porcentaje\":10,\"reglas\":[{\"atributo\":\"plan\"}]}")]
    [InlineData("{\"porcentaje\":10,\"usuarios\":[null]}")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Rechaza_segmentaciones_mal_escritas(string valor) => Assert.Throws<DominioException>(() => Flag(valor));

    [Fact]
    public void Un_flag_llega_a_su_lista_a_sus_reglas_y_a_su_porcentaje()
    {
        var s = Segmentacion.Leer(Flag("""{"porcentaje":20,"usuarios":["ana"],"reglas":[{"atributo":"plan","valores":["pro"]}]}"""))!;
        Assert.Equal(MotivoFlag.Segmento, s.Evaluar("f", "ana", Nada)!.Motivo);
        Assert.True(s.Evaluar("f", null, new Dictionary<string, string> { ["plan"] = "pro" })!.Valor);
        Assert.Null(s.Evaluar("f", null, Nada));

        var usuarios = Enumerable.Range(0, 10_000).Select(i => $"u{i}").ToList();
        var activos = usuarios.Where(u => s.Evaluar("f", u, Nada)!.Valor).ToHashSet();
        Assert.InRange(activos.Count, 1800, 2200);
        // Al subir el porcentaje nadie lo pierde, y otro flag elige a otros.
        Assert.All(activos, u => Assert.True((s with { Porcentaje = 30 }).Evaluar("f", u, Nada)!.Valor));
        Assert.InRange(activos.Count(u => s.Evaluar("otro", u, Nada)!.Valor), 300, 500);
    }

    // Vectores del apéndice B de RFC 6238, con los últimos seis dígitos.
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(20000000000, "353130")]
    public void Totp_cumple_el_estandar(long segundos, string codigo) =>
        Assert.Equal(codigo, Totp.Codigo("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", DateTimeOffset.FromUnixTimeSeconds(segundos).UtcDateTime));

    [Fact]
    public void Un_codigo_totp_sirve_una_vez_y_admite_un_pequeno_desfase()
    {
        var secreto = Totp.NuevoSecreto();
        Assert.Equal(32, secreto.Length);
        var codigo = Totp.Codigo(secreto, Ahora);
        var paso = Totp.Verificar(secreto, codigo, null, Ahora.AddSeconds(30));
        Assert.NotNull(paso);
        Assert.Null(Totp.Verificar(secreto, codigo, paso, Ahora));
        Assert.Null(Totp.Verificar(secreto, codigo, null, Ahora.AddSeconds(90)));
    }

    [Fact]
    public void Cada_codigo_de_recuperacion_se_gasta()
    {
        var usuario = new Usuario("ana", "hash", false, Ahora);
        usuario.PrepararSegundoFactor("cifrado");
        var codigos = usuario.ActivarSegundoFactor(1);
        Assert.Equal(10, codigos.Distinct().Count());
        Assert.True(usuario.UsarRecuperacion(codigos[3].ToUpperInvariant()));
        Assert.False(usuario.UsarRecuperacion(codigos[3]));
        Assert.False(usuario.UsarRecuperacion(""));
    }
}
