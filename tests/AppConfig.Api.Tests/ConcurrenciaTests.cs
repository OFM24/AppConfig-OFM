using System.Net;
using System.Net.Http.Json;
using AppConfig.Domain;
using MySqlConnector;
using static AppConfig.Api.Tests.ApiFactory;

namespace AppConfig.Api.Tests;

/// <summary>Reglas que abarcan varias filas, con cambios simultáneos o a medias.</summary>
[Collection(Coleccion.Nombre)]
public class ConcurrenciaTests(ApiFactory api)
{
    private const string Filas =
        "SELECT c.EntornoId FROM configuraciones c JOIN entornos e ON e.Id = c.EntornoId JOIN proyectos p ON p.Id = e.ProyectoId";

    private static async Task EjecutarAsync(MySqlConnection conexion, string sql, MySqlTransaction? transaccion = null)
    {
        await using var orden = new MySqlCommand(sql, conexion, transaccion);
        await orden.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Retiene unas filas mientras llegan las peticiones: todas leen y comprueban lo mismo antes de que ninguna pueda escribir.
    /// </summary>
    /// <param name="mientras">Lo que cambia otra persona justo antes de soltarlas.</param>
    private async Task<List<HttpStatusCode>> ALaVezAsync(
        string retener,
        string? mientras,
        params Func<Task<HttpResponseMessage>>[] peticiones
    )
    {
        await using var conexion = await api.ConexionAsync();
        await using var transaccion = await conexion.BeginTransactionAsync();
        await EjecutarAsync(conexion, retener, transaccion);
        var enCurso = peticiones.Select(p => p()).ToList();
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.DoesNotContain(enCurso, p => p.IsCompleted);
        if (mientras is not null)
            await EjecutarAsync(conexion, mientras, transaccion);
        await transaccion.CommitAsync();
        return (await Task.WhenAll(enCurso)).Select(r => r.StatusCode).ToList();
    }

    [Fact]
    public async Task Publicar_a_la_vez_en_la_base_y_en_un_entorno_no_deja_un_secreto_en_claro()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);

        var estados = await ALaVezAsync(
            $"{Filas} WHERE p.Clave = '{ruta.Split('/')[3]}' FOR UPDATE",
            null,
            () => admin.PublicarAsync(ruta + "base", 0, ("Token", "Secreto", "oculto")),
            () => admin.PublicarAsync(ruta + "dev", 0, ("Token", "Texto", "a-la-vista"))
        );

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], estados.Order());
    }

    [Fact]
    public async Task Publicar_a_la_vez_en_dos_entornos_que_no_se_afectan_no_es_un_conflicto()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);

        var estados = await ALaVezAsync(
            $"{Filas} WHERE p.Clave = '{ruta.Split('/')[3]}' FOR UPDATE",
            null,
            () => admin.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1")),
            () => admin.PublicarAsync(ruta + "dev", 0, ("A", "Texto", "2"))
        );

        Assert.All(estados, e => Assert.Equal(HttpStatusCode.OK, e));
    }

    [Fact]
    public async Task No_se_publica_con_unas_reglas_que_acaban_de_cambiar()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var clave = ruta.Split('/')[3];

        var estados = await ALaVezAsync(
            $"{Filas} WHERE p.Clave = '{clave}' FOR UPDATE",
            $$"""INSERT INTO reglas (ProyectoId, Version, Reglas) SELECT Id, 1, '[{"Clave":"Nivel","Valores":["alto"]}]' FROM proyectos WHERE Clave = '{{clave}}'""",
            () => admin.PublicarAsync(ruta + "dev", 0, ("Nivel", "Texto", "bajo"))
        );

        Assert.Equal([HttpStatusCode.Conflict], estados);
        Assert.Equal(0, (await admin.LeerAsync(ruta + "dev/config"))["version"]!.GetValue<int>());
    }

    [Fact]
    public async Task Dos_administradores_que_se_degradan_a_la_vez_no_dejan_el_panel_sin_ninguno()
    {
        var admin = await api.EntrarAsync();
        var (otro, id) = await api.UsuarioAsync(admin);
        (await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { esAdmin = true, activo = true })).EnsureSuccessStatusCode();
        var primero = (await admin.LeerAsync("/api/usuarios")).AsArray().Single(u => u!["nombre"]!.GetValue<string>() == "admin")![
            "id"
        ]!.GetValue<string>();
        try
        {
            var estados = await ALaVezAsync(
                "SELECT Id FROM usuarios FOR UPDATE",
                null,
                () => admin.PutAsJsonAsync($"/api/usuarios/{id}", new { esAdmin = false, activo = true }),
                () => otro.PutAsJsonAsync($"/api/usuarios/{primero}", new { esAdmin = false, activo = true })
            );

            Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.BadRequest], estados.Order());
        }
        finally
        {
            // Las demás pruebas usan el mismo servidor y necesitan a "admin".
            await using var conexion = await api.ConexionAsync();
            await EjecutarAsync(conexion, "UPDATE usuarios SET EsAdmin = (Nombre = 'admin')");
        }
    }

    [Fact]
    public async Task Proteger_un_entorno_a_la_vez_que_se_quita_a_su_segundo_editor_no_lo_deja_sin_quien_apruebe()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var (_, id) = await api.UsuarioAsync(admin);
        foreach (var entorno in new[] { "base", "prod" })
            (await ConcederAsync(admin, id, ruta, entorno, "Editor")).EnsureSuccessStatusCode();

        var estados = await ALaVezAsync(
            "SELECT e.Id FROM entornos e JOIN permisos p ON p.EntornoId = e.Id FOR UPDATE",
            null,
            () => admin.PutAsJsonAsync(ruta + "prod/proteccion", new { protegido = true }),
            () => ConcederAsync(admin, id, ruta, "prod", null)
        );

        Assert.Single(estados, HttpStatusCode.BadRequest);
        Assert.Single(estados, e => e is HttpStatusCode.OK or HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task No_se_publica_sin_aprobacion_si_el_entorno_se_protege_mientras_tanto()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var clave = ruta.Split('/')[3];

        var estados = await ALaVezAsync(
            $"SELECT Id FROM proyectos WHERE Clave = '{clave}' FOR UPDATE",
            $"UPDATE entornos e JOIN proyectos p ON p.Id = e.ProyectoId SET e.Protegido = 1 WHERE p.Clave = '{clave}' AND e.Nombre = 'prod'",
            () => admin.PublicarAsync(ruta + "prod", 0, ("A", "Texto", "1"))
        );

        Assert.Equal([HttpStatusCode.Conflict], estados);
        Assert.Equal(0, (await admin.LeerAsync(ruta + "prod/config"))["version"]!.GetValue<int>());
        // Se ha protegido a mano y solo lo edita "admin": si se quedase, las demás pruebas no podrían degradar a nadie.
        (await admin.DeleteAsync($"/api/proyectos/{clave}?confirmar={clave}")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Proteger_un_entorno_espera_a_que_acaben_las_publicaciones_del_proyecto()
    {
        var admin = await api.EntrarAsync();
        var ruta = await ProyectoAsync(admin);
        var (_, id) = await api.UsuarioAsync(admin);
        foreach (var entorno in new[] { "base", "prod" })
            (await ConcederAsync(admin, id, ruta, entorno, "Editor")).EnsureSuccessStatusCode();

        var estados = await ALaVezAsync($"SELECT Id FROM proyectos WHERE Clave = '{ruta.Split('/')[3]}' FOR UPDATE", null, () =>
            admin.PutAsJsonAsync(ruta + "prod/proteccion", new { protegido = true })
        );

        Assert.Equal([HttpStatusCode.OK], estados);
    }

    [Theory]
    [InlineData("PasswordHash = 'otra'")]
    [InlineData("Activo = 0")]
    public async Task No_se_entra_con_lo_que_deja_de_valer_mientras_se_comprueba(string cambio)
    {
        var (dueno, id) = await api.UsuarioAsync(await api.EntrarAsync());
        var nombre = (await dueno.LeerAsync("/api/sesion"))["nombre"]!.GetValue<string>();
        var otro = api.Anonimo();

        var estados = await ALaVezAsync(
            $"SELECT Id FROM usuarios WHERE Id = '{id}' FOR UPDATE",
            $"UPDATE usuarios SET {cambio} WHERE Id = '{id}'; DELETE FROM sesiones WHERE UsuarioId = '{id}'",
            () => otro.PostAsJsonAsync("/api/sesion", new { usuario = nombre, password = Password })
        );

        Assert.Equal([HttpStatusCode.Unauthorized], estados);
        await using var conexion = await api.ConexionAsync();
        await using var abiertas = new MySqlCommand($"SELECT COUNT(*) FROM sesiones WHERE UsuarioId = '{id}'", conexion);
        Assert.Equal(0L, await abiertas.ExecuteScalarAsync());
    }

    [Fact]
    public async Task El_segundo_paso_no_abre_la_sesion_si_se_cierran_todas_mientras_se_comprueba_el_codigo()
    {
        var (dueno, id) = await api.UsuarioAsync(await api.EntrarAsync());
        var nombre = (await dueno.LeerAsync("/api/sesion"))["nombre"]!.GetValue<string>();
        var secreto = (await (await dueno.PostAsync("/api/cuenta/2fa", null)).JsonAsync())["secreto"]!.GetValue<string>();
        var anterior = Totp.Codigo(secreto, DateTime.UtcNow.AddSeconds(-30));
        (await dueno.PostAsJsonAsync("/api/cuenta/2fa/activar", new { valor = anterior })).EnsureSuccessStatusCode();
        var otro = await api.EntrarAsync(nombre, Password);

        var estados = await ALaVezAsync(
            $"SELECT Id FROM usuarios WHERE Id = '{id}' FOR UPDATE",
            $"UPDATE usuarios SET PasswordHash = 'otra' WHERE Id = '{id}'; DELETE FROM sesiones WHERE UsuarioId = '{id}'",
            () => otro.PostAsJsonAsync("/api/sesion/codigo", new { valor = Totp.Codigo(secreto, DateTime.UtcNow) })
        );

        Assert.Equal([HttpStatusCode.Unauthorized], estados);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otro.GetAsync("/api/sesion")).StatusCode);
    }

    [Fact]
    public async Task Si_no_se_pueden_cerrar_las_sesiones_tampoco_se_guarda_el_cambio_que_las_cierra()
    {
        var admin = await api.EntrarAsync();
        var (conPassword, _) = await api.UsuarioAsync(admin);
        var (_, idDesactivado) = await api.UsuarioAsync(admin);
        var (conCodigo, idConCodigo) = await api.UsuarioAsync(admin);
        var secreto = (await (await conCodigo.PostAsync("/api/cuenta/2fa", null)).JsonAsync())["secreto"]!.GetValue<string>();
        (
            await conCodigo.PostAsJsonAsync("/api/cuenta/2fa/activar", new { valor = Totp.Codigo(secreto, DateTime.UtcNow) })
        ).EnsureSuccessStatusCode();
        var nombre = (await conPassword.LeerAsync("/api/sesion"))["nombre"]!.GetValue<string>();

        await using var conexion = await api.ConexionAsync();
        await EjecutarAsync(
            conexion,
            "CREATE TRIGGER sin_borrar BEFORE DELETE ON sesiones FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Fallo de prueba'"
        );
        try
        {
            HttpResponseMessage[] respuestas =
            [
                await conPassword.PostAsJsonAsync("/api/sesion/password", new { actual = Password, nueva = "otra-clave-de-prueba" }),
                await admin.PutAsJsonAsync($"/api/usuarios/{idDesactivado}", new { esAdmin = false, activo = false }),
                await admin.DeleteAsync($"/api/usuarios/{idConCodigo}/2fa"),
            ];
            Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode));
        }
        finally
        {
            await EjecutarAsync(conexion, "DROP TRIGGER sin_borrar");
        }

        await api.EntrarAsync(nombre, Password); // Sigue siendo la suya.
        var usuarios = (await admin.LeerAsync("/api/usuarios")).AsArray().ToDictionary(u => u!["id"]!.GetValue<string>());
        Assert.True(usuarios[idDesactivado]!["activo"]!.GetValue<bool>());
        Assert.True(usuarios[idConCodigo]!["segundoFactor"]!.GetValue<bool>());
    }
}
