using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MySqlConnector;
using OpenFeature.Model;
using OpenFeature.Providers.Ofrep;
using OpenFeature.Providers.Ofrep.Configuration;
using static AppConfig.Api.Tests.ApiFactory;

namespace AppConfig.Api.Tests;

/// <summary>Exclusiones, referencias, reglas, comparación, aprobaciones y flags segmentados.</summary>
[Collection(Coleccion.Nombre)]
public class PublicacionTests(ApiFactory api)
{
    private static string Proyecto(string ruta) => "/api/proyectos/" + ruta.Split('/')[3];

    private async Task<string> ValoresAsync(HttpClient admin, string entorno) =>
        (await api.Aplicacion(await KeyAsync(admin, entorno)).LeerAsync("/api/v1/config"))["valores"]!.ToJsonString();

    private static async Task RechazadoAsync(HttpResponseMessage respuesta, string contiene)
    {
        Assert.Equal(HttpStatusCode.BadRequest, respuesta.StatusCode);
        Assert.Contains(contiene, JsonNode.Parse(await respuesta.Content.ReadAsStringAsync())!["detail"]!.GetValue<string>());
    }

    private static Task<HttpResponseMessage> ExcluirAsync(HttpClient http, string entorno, int version, string clave) =>
        http.PostAsJsonAsync(entorno + "/versiones", new { versionEsperada = version, cambios = new[] { new { clave, excluir = true } } });

    [Fact]
    public async Task Un_entorno_puede_excluir_lo_que_hereda()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "base", 0, ("A", "Texto", "1"), ("B", "Secreto", "2"))).JsonAsync();
        await (await ExcluirAsync(admin, ruta + "prod", 0, "B")).JsonAsync();
        Assert.Equal("""{"A":"1"}""", await ValoresAsync(admin, ruta + "prod"));
        Assert.Equal("""{"A":"1","B":"2"}""", await ValoresAsync(admin, ruta + "dev"));
        await RechazadoAsync(await ExcluirAsync(admin, ruta + "prod", 1, "NoExiste"), "NoExiste");
        await RechazadoAsync(await ExcluirAsync(admin, ruta + "base", 1, "A"), "base");

        // Si la base la quita, la exclusión que queda no estorba. Al quitarla, se vuelve a heredar.
        await (await admin.PublicarAsync(ruta + "base", 1, ("B", "Secreto", null))).JsonAsync();
        await (await admin.PublicarAsync(ruta + "prod", 1, ("C", "Texto", "3"))).JsonAsync();
        await (await admin.PublicarAsync(ruta + "base", 2, ("B", "Secreto", "4"))).JsonAsync();
        await (await admin.PublicarAsync(ruta + "prod", 2, ("B", "Secreto", null))).JsonAsync();
        Assert.Equal("""{"A":"1","B":"4","C":"3"}""", await ValoresAsync(admin, ruta + "prod"));
    }

    [Fact]
    public async Task Las_referencias_usan_los_valores_de_cada_entorno_y_no_se_ven_en_el_panel()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (
            await admin.PublicarAsync(
                ruta + "base",
                0,
                ("Db:Host", "Texto", "localhost"),
                ("Db:Password", "Secreto", "clave-oculta"),
                ("Db:Cadena", "Texto", "Server=${Db:Host};Password=${Db:Password}")
            )
        ).JsonAsync();
        await (await admin.PublicarAsync(ruta + "prod", 0, ("Db:Host", "Texto", "db.prod"))).JsonAsync();
        Assert.Contains("Server=db.prod;Password=clave-oculta", await ValoresAsync(admin, ruta + "prod"));
        Assert.DoesNotContain("clave-oculta", (await admin.LeerAsync(ruta + "prod/config")).ToJsonString());

        await RechazadoAsync(await admin.PublicarAsync(ruta + "dev", 0, ("X", "Texto", "${NoExiste}")), "NoExiste");
        // Quitar de la base algo que usa otro entorno lo rompería.
        await (await admin.PublicarAsync(ruta + "prod", 1, ("Aviso", "Texto", "${Db:Password}"))).JsonAsync();
        await RechazadoAsync(
            await admin.PublicarAsync(ruta + "base", 1, ("Db:Password", "Secreto", null), ("Db:Cadena", "Texto", null)),
            "Afecta a prod"
        );
    }

    [Fact]
    public async Task Las_reglas_frenan_lo_que_no_cumple()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "dev", 0, ("Reintentos", "Numero", "99"))).JsonAsync();
        var reglas = await (
            await admin.PutAsJsonAsync(
                Proyecto(ruta) + "/reglas",
                new
                {
                    versionEsperada = 0,
                    reglas = new object[]
                    {
                        new
                        {
                            clave = "Reintentos",
                            minimo = 1,
                            maximo = 5,
                        },
                        new { clave = "Url", obligatoria = true },
                        new { clave = "Cors", esquema = """{"type":"array","items":{"type":"string"}}""" },
                    },
                }
            )
        ).JsonAsync();
        Assert.Contains(reglas["problemas"]!.AsArray(), p =>
            p!["entorno"]!.GetValue<string>() == "dev" && p["mensaje"]!.GetValue<string>().Contains("Reintentos")
        );

        await RechazadoAsync(await admin.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1")), "'Url' es obligatoria");
        await RechazadoAsync(await admin.PublicarAsync(ruta + "base", 0, ("Reintentos", "Numero", "6")), "entre 1 y 5");
        await RechazadoAsync(await admin.PublicarAsync(ruta + "base", 0, ("Cors", "Json", "[1]")), "esquema");
        // Lo que ya incumplía dev no impide publicar en la base.
        await (
            await admin.PublicarAsync(
                ruta + "base",
                0,
                ("Reintentos", "Numero", "3"),
                ("Url", "Texto", "https://x"),
                ("Cors", "Json", "[\"a\"]")
            )
        ).JsonAsync();
        await (await admin.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1"))).JsonAsync();
        await RechazadoAsync(await admin.PublicarAsync(ruta + "base", 1, ("Url", "Texto", null)), "Url");

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await admin.PutAsJsonAsync(Proyecto(ruta) + "/reglas", new { versionEsperada = 0, reglas = Array.Empty<object>() })).StatusCode
        );
        await RechazadoAsync(
            await admin.PutAsJsonAsync(
                Proyecto(ruta) + "/reglas",
                new { versionEsperada = 1, reglas = new[] { new { clave = "A", esquema = "{" } } }
            ),
            "esquema"
        );
    }

    [Fact]
    public async Task Compara_dos_entornos_y_copia_los_cambios()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (await admin.PublicarAsync(ruta + "base", 0, ("Comun", "Texto", "1"), ("Sobra", "Texto", "1"))).JsonAsync();
        await (
            await admin.PublicarAsync(
                ruta + "staging",
                0,
                ("Token", "Secreto", "nuevo-secreto"),
                ("Igual", "Secreto", "mismo"),
                ("Nueva", "Numero", "2")
            )
        ).JsonAsync();
        await (await ExcluirAsync(admin, ruta + "staging", 1, "Sobra")).JsonAsync();
        await (
            await admin.PublicarAsync(
                ruta + "prod",
                0,
                ("Token", "Secreto", "viejo"),
                ("Igual", "Secreto", "mismo"),
                ("Comun", "Texto", "otro"),
                ("SoloProd", "Texto", "x")
            )
        ).JsonAsync();

        var comparacion = await admin.LeerAsync(Proyecto(ruta) + "/comparar?de=staging&a=prod");
        Assert.Equal(
            ["Comun", "Nueva", "Sobra", "SoloProd", "Token"],
            comparacion["diferencias"]!.AsArray().Select(d => d!["clave"]!.GetValue<string>())
        );
        Assert.DoesNotContain("nuevo-secreto", comparacion.ToJsonString());

        // Sin permiso de edición en staging no se puede sacar de allí un secreto copiándolo a otro sitio.
        var (junior, id) = await api.UsuarioAsync(admin);
        (await ConcederAsync(admin, id, ruta, "staging", "Lector")).EnsureSuccessStatusCode();
        (await ConcederAsync(admin, id, ruta, "prod", "Editor")).EnsureSuccessStatusCode();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (
                await junior.PostAsJsonAsync(
                    ruta + "prod/copiar",
                    new
                    {
                        de = "staging",
                        versionEsperada = 1,
                        claves = new[] { "Token" },
                    }
                )
            ).StatusCode
        );

        await (
            await junior.PostAsJsonAsync(
                ruta + "prod/copiar",
                new
                {
                    de = "staging",
                    versionEsperada = 1,
                    claves = new[] { "Nueva" },
                }
            )
        ).JsonAsync();
        await (
            await admin.PostAsJsonAsync(
                ruta + "prod/copiar",
                new
                {
                    de = "staging",
                    versionEsperada = 2,
                    claves = new[] { "Token", "Comun", "Sobra", "SoloProd" },
                }
            )
        ).JsonAsync();
        Assert.Empty((await admin.LeerAsync(Proyecto(ruta) + "/comparar?de=staging&a=prod"))["diferencias"]!.AsArray());
        Assert.Equal(await ValoresAsync(admin, ruta + "staging"), await ValoresAsync(admin, ruta + "prod"));
    }

    [Fact]
    public async Task Copiar_a_un_entorno_protegido_no_consta_como_copiado_hasta_que_se_aprueba()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        async Task<string[]> AccionesAsync(string entorno) =>
            [
                .. (await admin.LeerAsync("/api/auditoria"))
                    .AsArray()
                    .Where(r => r!["ambito"]?.GetValue<string>() == $"{ruta.Split('/')[3]}/{entorno}")
                    .Select(r => $"{r!["accion"]!.GetValue<string>()} {r["detalle"]?.GetValue<string>()}")
                    .Reverse(),
            ];
        await (await admin.PublicarAsync(ruta + "staging", 0, ("A", "Texto", "1"), ("B", "Texto", "2"))).JsonAsync();
        await (
            await admin.PostAsJsonAsync(
                ruta + "dev/copiar",
                new
                {
                    de = "staging",
                    versionEsperada = 0,
                    claves = new[] { "A", "B" },
                }
            )
        ).JsonAsync();
        Assert.Equal(["config.copiada v1, 2 claves de staging: Copia de staging"], await AccionesAsync("dev"));

        var (ana, id) = await api.UsuarioAsync(admin);
        foreach (var entorno in new[] { "prod", "base", "staging" })
            (await ConcederAsync(admin, id, ruta, entorno, "Editor")).EnsureSuccessStatusCode();
        await (await admin.PutAsJsonAsync(Proyecto(ruta) + "/entornos/prod/proteccion", new { protegido = true })).JsonAsync();
        var enviada = await (
            await ana.PostAsJsonAsync(
                ruta + "prod/copiar",
                new
                {
                    de = "staging",
                    versionEsperada = 0,
                    claves = new[] { "A" },
                    comentario = "Para la demo",
                }
            )
        ).JsonAsync();
        Assert.Equal(
            ["propuesta.creada 1 clave de staging: Para la demo"],
            (await AccionesAsync("prod")).Where(a => !a.StartsWith("permiso.") && !a.StartsWith("entorno."))
        );
        (
            await admin.PostAsync($"{ruta}prod/propuestas/{enviada["propuesta"]!.GetValue<string>()}/aprobar", null)
        ).EnsureSuccessStatusCode();
        Assert.StartsWith("propuesta.aprobada v1", (await AccionesAsync("prod"))[^1]);
    }

    [Fact]
    public async Task En_un_entorno_protegido_otra_persona_aprueba_el_cambio()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        // En otro servidor vacío solo existe un administrador: nadie podría aprobar.
        var solo = api.Otro([]);
        var unico = await solo.EntrarAsync();
        await RechazadoAsync(
            await unico.PutAsJsonAsync(Proyecto(await ProyectoAsync(unico)) + "/entornos/prod/proteccion", new { protegido = true }),
            "dos personas"
        );
        await ((IAsyncLifetime)solo).DisposeAsync();

        var (ana, id) = await api.UsuarioAsync(admin);
        (await ConcederAsync(admin, id, ruta, "prod", "Editor")).EnsureSuccessStatusCode();
        (await ConcederAsync(admin, id, ruta, "base", "Editor")).EnsureSuccessStatusCode();
        var protegido = await (
            await admin.PutAsJsonAsync(Proyecto(ruta) + "/entornos/prod/proteccion", new { protegido = true })
        ).JsonAsync();
        Assert.Equal(
            ["base", "prod"],
            protegido["entornos"]!.AsArray().Where(e => e!["protegido"]!.GetValue<bool>()).Select(e => e!["nombre"]!.GetValue<string>())
        );

        var enviada = await (
            await ana.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1"), ("Token", "Secreto", "muy-oculto"))
        ).JsonAsync();
        var propuesta = $"{ruta}prod/propuestas/{enviada["propuesta"]!.GetValue<string>()}";
        Assert.Equal(0, enviada["version"]!.GetValue<int>());
        Assert.Equal("{}", await ValoresAsync(admin, ruta + "prod"));
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.PostAsync(propuesta + "/aprobar", null)).StatusCode);
        Assert.Contains((await admin.LeerAsync("/api/avisos"))["propuestas"]!.AsArray(), a =>
            a!["proyecto"]!.GetValue<string>() == ruta.Split('/')[3]
        );
        Assert.DoesNotContain("muy-oculto", (await admin.LeerAsync(ruta + "prod/propuestas")).ToJsonString());

        Assert.Equal(1, (await (await admin.PostAsync(propuesta + "/aprobar", null)).JsonAsync())["version"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(propuesta + "/aprobar", null)).StatusCode);
        Assert.Equal("""{"A":"1","Token":"muy-oculto"}""", await ValoresAsync(admin, ruta + "prod"));

        // Quien crea una API key de escritura no puede aprobar lo que se publique con ella.
        var ci = await KeyAsync(admin, ruta + "prod", new { nombre = "ci", alcance = "Escritura" });
        var porApi = await (
            await api.Aplicacion(ci)
                .PostAsJsonAsync(
                    "/api/v1/config",
                    new
                    {
                        cambios = new[]
                        {
                            new
                            {
                                clave = "A",
                                tipo = "Texto",
                                valor = "2",
                            },
                        },
                    }
                )
        ).JsonAsync();
        propuesta = $"{ruta}prod/propuestas/{porApi["propuesta"]!.GetValue<string>()}";
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(propuesta + "/aprobar", null)).StatusCode);
        await (await ana.PostAsync(propuesta + "/aprobar", null)).JsonAsync();
        // Volver atrás también se propone.
        Assert.NotNull(
            (await (await ana.PostAsJsonAsync(ruta + "prod/versiones/1/revertir", new { versionEsperada = 2 })).JsonAsync())["propuesta"]
        );
    }

    [Fact]
    public async Task Un_entorno_protegido_no_se_puede_quedar_sin_dos_personas_que_lo_editen()
    {
        const string Motivo = "se quedaría con menos de dos personas";
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var (_, id) = await api.UsuarioAsync(admin);
        foreach (var entorno in new[] { "prod", "base" })
            (await ConcederAsync(admin, id, ruta, entorno, "Editor")).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(ruta + "prod/proteccion", new { protegido = true })).EnsureSuccessStatusCode();

        await RechazadoAsync(await ConcederAsync(admin, id, ruta, "prod", "Lector"), Motivo);
        await RechazadoAsync(await ConcederAsync(admin, id, ruta, "base", null), Motivo);
        await RechazadoAsync(await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { esAdmin = false, activo = false }), Motivo);

        var (_, relevo) = await api.UsuarioAsync(admin);
        foreach (var entorno in new[] { "prod", "base" })
            (await ConcederAsync(admin, relevo, ruta, entorno, "Editor")).EnsureSuccessStatusCode();
        (await ConcederAsync(admin, id, ruta, "prod", null)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Las_reglas_se_leen_y_se_escriben_con_el_formato_que_ya_hay_guardado()
    {
        const string Guardado = """
            [{"Clave":"Cors","Obligatoria":false,"Minimo":null,"Maximo":null,"Valores":null,"Esquema":"{\u0022type\u0022:\u0022array\u0022}"},{"Clave":"Nivel","Obligatoria":true,"Minimo":1,"Maximo":2.50,"Valores":["1","2.50"],"Esquema":null}]
            """;
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await using var conexion = await api.ConexionAsync();
        await using var insertar = new MySqlCommand(
            "INSERT INTO reglas (ProyectoId, Version, Reglas) SELECT Id, 1, @reglas FROM proyectos WHERE Clave = @clave",
            conexion
        );
        insertar.Parameters.AddWithValue("@reglas", Guardado);
        insertar.Parameters.AddWithValue("@clave", ruta.Split('/')[3]);
        await insertar.ExecuteNonQueryAsync();

        var leidas = (await admin.LeerAsync(Proyecto(ruta) + "/reglas"))["reglas"]!;
        Assert.Equal("""{"type":"array"}""", leidas[0]!["esquema"]!.GetValue<string>());
        Assert.Equal(2.50m, leidas[1]!["maximo"]!.GetValue<decimal>());

        (await admin.PutAsJsonAsync(Proyecto(ruta) + "/reglas", new { versionEsperada = 1, reglas = leidas })).EnsureSuccessStatusCode();
        await using var leer = new MySqlCommand(
            "SELECT Reglas FROM reglas JOIN proyectos ON Id = ProyectoId WHERE Clave = @clave AND Version = 2",
            conexion
        );
        leer.Parameters.AddWithValue("@clave", ruta.Split('/')[3]);
        Assert.Equal(Guardado, await leer.ExecuteScalarAsync());
    }

    [Fact]
    public async Task El_cliente_de_OpenFeature_evalua_los_flags_segmentados()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        await (
            await admin.PublicarAsync(
                ruta + "prod",
                0,
                ("pago", "Flag", """{"porcentaje":50,"usuarios":["ana"],"reglas":[{"atributo":"plan","valores":["pro"]}]}"""),
                ("simple", "Flag", "true"),
                ("A", "Texto", "1")
            )
        ).JsonAsync();
        // Los clientes que solo entienden sí o no lo reciben apagado mientras no sea para todos.
        Assert.Equal(
            """{"pago":false,"simple":true}""",
            (await api.Aplicacion(await KeyAsync(admin, ruta + "prod")).LeerAsync("/api/v1/config"))["flags"]!.ToJsonString()
        );

        var key = await KeyAsync(admin, ruta + "prod", new { nombre = "web", alcance = "Flags" });
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Aplicacion(key).GetAsync("/api/v1/config")).StatusCode);
        var http = api.Aplicacion(key);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await http.PostAsJsonAsync("/ofrep/v1/evaluate/flags/A", new { context = new { } })).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await http.PostAsJsonAsync("/ofrep/v1/evaluate/flags/pago", new { context = new { } })).StatusCode
        );

        var peticion = new { context = new { targetingKey = "u1" } };
        var todos = await http.PostAsJsonAsync("/ofrep/v1/evaluate/flags", peticion);
        Assert.Equal(2, (await todos.JsonAsync())["flags"]!.AsArray().Count);
        var repetida = new HttpRequestMessage(HttpMethod.Post, "/ofrep/v1/evaluate/flags") { Content = JsonContent.Create(peticion) };
        repetida.Headers.IfNoneMatch.Add(todos.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await http.SendAsync(repetida)).StatusCode);

        // El cliente oficial necesita un puerto de verdad.
        await using var servidor = api.Otro([], mismaBase: true);
        servidor.UseKestrel(0);
        servidor.StartServer();
        var opciones = new OfrepOptions(servidor.ClientOptions.BaseAddress.ToString());
        opciones.Headers["X-Api-Key"] = key;
        using var proveedor = new OfrepProvider(opciones);
        EvaluationContext Contexto(string usuario, string plan) =>
            EvaluationContext.Builder().SetTargetingKey(usuario).Set("plan", plan).Build();
        var ana = await proveedor.ResolveBooleanValueAsync("pago", false, Contexto("ana", "gratis"));
        Assert.Equal((true, "TARGETING_MATCH"), (ana.Value, ana.Reason));
        Assert.True((await proveedor.ResolveBooleanValueAsync("pago", false, Contexto("luis", "pro"))).Value);
        Assert.True((await proveedor.ResolveBooleanValueAsync("simple", false, null)).Value);
        Assert.Equal(
            OpenFeature.Constant.ErrorType.FlagNotFound,
            (await proveedor.ResolveBooleanValueAsync("no-existe", false, null)).ErrorType
        );
    }
}
