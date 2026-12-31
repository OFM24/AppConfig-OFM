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
    private static async Task EjecutarAsync(MySqlConnection conexion, string sql, MySqlTransaction? transaccion = null)
    {
        await using var orden = new MySqlCommand(sql, conexion, transaccion);
        await orden.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Si_no_se_pueden_cerrar_las_sesiones_tampoco_se_guarda_el_cambio_que_las_cierra()
    {
        var admin = await api.EntrarAsync();
        var (conPassword, _) = await api.UsuarioAsync(admin);
        var (_, idDesactivado) = await api.UsuarioAsync(admin);
        var (conCodigo, idConCodigo) = await api.UsuarioAsync(admin);
        var secreto = (await (await conCodigo.PostAsync("/api/cuenta/2fa", null)).JsonAsync())["secreto"]!.GetValue<string>();
        (await conCodigo.PostAsJsonAsync("/api/cuenta/2fa/activar", new { valor = Totp.Codigo(secreto, DateTime.UtcNow) })).EnsureSuccessStatusCode();
        var nombre = (await conPassword.LeerAsync("/api/sesion"))["nombre"]!.GetValue<string>();

        await using var conexion = await api.ConexionAsync();
        await EjecutarAsync(conexion, "CREATE TRIGGER sin_borrar BEFORE DELETE ON sesiones FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Fallo de prueba'");
        try
        {
            HttpResponseMessage[] respuestas =
            [
                await conPassword.PostAsJsonAsync("/api/sesion/password", new { actual = Password, nueva = "otra-clave-de-prueba" }),
                await admin.PutAsJsonAsync($"/api/usuarios/{idDesactivado}", new { esAdmin = false, activo = false }),
                await admin.DeleteAsync($"/api/usuarios/{idConCodigo}/2fa")
            ];
            Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode));
        }
        finally { await EjecutarAsync(conexion, "DROP TRIGGER sin_borrar"); }

        await api.EntrarAsync(nombre, Password); // Sigue siendo la suya.
        var usuarios = (await admin.LeerAsync("/api/usuarios")).AsArray().ToDictionary(u => u!["id"]!.GetValue<string>());
        Assert.True(usuarios[idDesactivado]!["activo"]!.GetValue<bool>());
        Assert.True(usuarios[idConCodigo]!["segundoFactor"]!.GetValue<bool>());
    }
}
