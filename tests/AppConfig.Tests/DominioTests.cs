using AppConfig.Domain;

namespace AppConfig.Tests;

public class DominioTests
{
    private static readonly DateTime Ahora = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Entrada E(string clave, string valor, TipoEntrada tipo = TipoEntrada.Texto) => Entrada.Crear(clave, tipo, valor, (_, v) => $"cifrado({v})");
    private static VersionConfiguracion? Publicar(Configuracion c, params Cambio[] cambios) => c.Aplicar(cambios, c.Version, "ana", null, Ahora);
    private static Cambio Definir(string clave, string valor, TipoEntrada tipo = TipoEntrada.Texto) => Cambio.Definir(E(clave, valor, tipo));

    [Fact]
    public void Un_entorno_hereda_de_la_base_y_solo_sobrescribe_lo_suyo()
    {
        var (comun, prod) = (new Configuracion(Guid.NewGuid()), new Configuracion(Guid.NewGuid()));
        Publicar(comun, Definir("Smtp:Host", "localhost"), Definir("Color", "azul"));
        Publicar(prod, Definir("smtp:host", "smtp.example.com"), Definir("Extra", "1"));

        var efectiva = Herencia.Resolver(comun, prod);

        Assert.Equal(["Color=azul", "Extra=1", "smtp:host=smtp.example.com"], efectiva.Select(e => $"{e.Entrada.Clave}={e.Entrada.Valor}"));
        Assert.Equal([true, false, false], efectiva.Select(e => e.Heredada));
        Assert.Equal("localhost", efectiva[2].ValorBase!.Valor);
        Assert.Equal(prod.EntornoId, efectiva[2].Origen);
    }

    [Fact]
    public void Un_secreto_de_la_base_no_se_puede_sobrescribir_en_texto_plano()
    {
        var (comun, prod) = (new Configuracion(Guid.NewGuid()), new Configuracion(Guid.NewGuid()));
        Publicar(comun, Definir("Db:Password", "x", TipoEntrada.Secreto));
        Publicar(prod, Definir("db:password", "y"));
        Assert.Throws<DominioException>(() => Herencia.ComprobarTipos(comun, [prod]));
    }

    [Fact]
    public void Revertir_crea_una_version_nueva_y_conserva_las_anteriores()
    {
        var c = new Configuracion(Guid.NewGuid());
        var v1 = Publicar(c, Definir("A", "1"))!;
        var v2 = Publicar(c, Definir("A", "2"), Definir("B", "x"))!;
        var v3 = c.Revertir(v1, 2, "luis", null, Ahora)!;

        Assert.Equal((3, "luis", "Vuelve a la versión 1"), (v3.Numero, v3.Autor, v3.Comentario));
        Assert.Equal(v1.Entradas, c.Entradas);
        Assert.Equal(2, v2.Entradas.Count);
        Assert.Equal(["A:2->1", "B:x->"], v3.Comparar(v2).Select(d => $"{d.Clave}:{d.Antes?.Valor}->{d.Despues?.Valor}"));
    }

    [Fact]
    public void Publicar_sobre_una_version_antigua_es_un_conflicto()
    {
        var c = new Configuracion(Guid.NewGuid());
        Publicar(c, Definir("A", "1"));
        Assert.Throws<ConflictoException>(() => c.Aplicar([Definir("A", "2")], 0, "ana", null, Ahora));
        Assert.Equal("1", c.Entradas.Single().Valor);
    }

    [Fact]
    public void Sin_cambios_reales_no_hay_version_nueva()
    {
        var c = new Configuracion(Guid.NewGuid());
        Publicar(c, Definir("A", "1"));
        Assert.Null(Publicar(c, Definir("A", "1"), Cambio.Quitar("NoExiste")));
        Assert.Equal(1, c.Version);
    }

    [Fact]
    public void No_se_admite_la_misma_clave_dos_veces() =>
        Assert.Throws<DominioException>(() => Publicar(new Configuracion(Guid.NewGuid()), Definir("a", "1"), Definir("A", "2")));

    [Theory]
    [InlineData("a", TipoEntrada.Numero, "1.5e3", true)]
    [InlineData("a", TipoEntrada.Numero, "uno", false)]
    [InlineData("a", TipoEntrada.Numero, "\"1\"", false)]
    [InlineData("a", TipoEntrada.Json, "{\"x\":[1]}", true)]
    [InlineData("a", TipoEntrada.Json, "{x}", false)]
    [InlineData("a", TipoEntrada.Flag, "TRUE", true)]
    [InlineData("a", TipoEntrada.Flag, "sí", false)]
    [InlineData("a", TipoEntrada.Secreto, "", false)]
    [InlineData("a", TipoEntrada.Texto, "", true)]
    [InlineData("a", (TipoEntrada)0, "x", false)]
    [InlineData("Smtp:Host.nombre-1", TipoEntrada.Texto, "x", true)]
    [InlineData("a::b", TipoEntrada.Texto, "x", false)]
    [InlineData("a b", TipoEntrada.Texto, "x", false)]
    [InlineData("", TipoEntrada.Texto, "x", false)]
    public void Valida_claves_y_valores(string clave, TipoEntrada tipo, string valor, bool valida)
    {
        if (valida) E(clave, valor, tipo);
        else Assert.Throws<DominioException>(() => E(clave, valor, tipo));
    }

    [Fact]
    public void Un_secreto_solo_guarda_el_texto_cifrado_y_no_se_escribe_al_imprimirlo()
    {
        var secreto = E("Clave", "hola", TipoEntrada.Secreto);
        Assert.Equal("cifrado(hola)", secreto.Valor);
        Assert.DoesNotContain("hola", secreto.ToString());
    }

    [Fact]
    public void Los_permisos_son_por_entorno_y_un_administrador_los_tiene_todos()
    {
        var (dev, prod) = (Guid.NewGuid(), Guid.NewGuid());
        var junior = new Usuario("junior", "hash", false, Ahora);
        junior.Conceder(dev, Nivel.Editor);
        Assert.Equal(Nivel.Editor, junior.NivelEn(dev));
        Assert.Null(junior.NivelEn(prod));
        junior.Conceder(dev, null);
        Assert.Null(junior.NivelEn(dev));
        Assert.Equal(Nivel.Editor, new Usuario("jefa", "hash", true, Ahora).NivelEn(prod));
    }

    [Fact]
    public void Cinco_fallos_bloquean_la_cuenta_un_tiempo()
    {
        var usuario = new Usuario("ana", "hash", false, Ahora);
        for (var i = 0; i < Usuario.FallosMaximo; i++)
        {
            Assert.True(usuario.PuedeEntrar(Ahora));
            usuario.RegistrarFallo(Ahora);
        }
        Assert.False(usuario.PuedeEntrar(Ahora));
        Assert.True(usuario.PuedeEntrar(Ahora + Usuario.DuracionBloqueo));
    }

    [Fact]
    public void Una_api_key_deja_de_valer_al_caducar_o_revocarla_y_no_guarda_su_valor()
    {
        var (key, valor) = ApiKey.Emitir(Guid.NewGuid(), "web", 30, "ana", Ahora);
        Assert.StartsWith(ApiKey.Prefijo, valor);
        Assert.NotEqual(valor, key.Hash);
        Assert.True(key.EstaVigente(Ahora.AddDays(29)));
        Assert.False(key.EstaVigente(Ahora.AddDays(30)));
        key.Revocar(Ahora);
        Assert.False(key.EstaVigente(Ahora));
    }

    [Fact]
    public void Un_proyecto_nace_con_su_base_y_no_repite_entornos()
    {
        var proyecto = new Proyecto("Tienda", "Tienda", Ahora);
        Assert.Equal(["base", "dev", "staging", "prod"], proyecto.Entornos.Select(e => e.Nombre));
        Assert.True(proyecto.Base.EsBase);
        Assert.Throws<ConflictoException>(() => proyecto.AgregarEntorno("DEV"));
    }
}
