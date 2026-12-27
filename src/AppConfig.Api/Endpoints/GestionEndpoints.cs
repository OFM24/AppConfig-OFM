using System.Security.Claims;
using AppConfig.Api.Seguridad;
using AppConfig.Application;
using AppConfig.Domain;

namespace AppConfig.Api.Endpoints;

/// <summary>API del panel, para personas con sesión. Los permisos los comprueban los casos de uso.</summary>
public static class GestionEndpoints
{
    public const string LimiteLogin = "login";

    private record Credencial(string Usuario, string Password);
    private record CambioPassword(string Actual, string Nueva);
    private record NuevoProyecto(string Clave, string Nombre);
    private record NuevoEntorno(string Nombre);
    private record Publicacion(int VersionEsperada, List<CambioPedido> Cambios, string? Comentario = null);
    private record Reversion(int VersionEsperada, string? Comentario = null);
    private record Revelacion(string Clave);
    private record NuevaKey(string Nombre, int? Dias = null);
    private record NuevoUsuario(string Nombre, string Password, bool EsAdmin = false);
    private record EstadoUsuario(bool EsAdmin, bool Activo, string? Password = null);
    private record NuevoPermiso(string Proyecto, string Entorno, Nivel? Nivel = null);

    public static void MapGestion(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization(Esquemas.Sesion);
        // Un formulario de otro sitio no puede enviar cabeceras propias: evita CSRF con la cookie de sesión.
        api.AddEndpointFilter(async (contexto, siguiente) =>
            HttpMethods.IsGet(contexto.HttpContext.Request.Method) || contexto.HttpContext.Request.Headers.ContainsKey("X-Requested-With")
                ? await siguiente(contexto)
                : Results.Problem("Falta la cabecera X-Requested-With.", statusCode: StatusCodes.Status400BadRequest));

        MapSesion(api.MapGroup("/sesion"));
        MapProyectos(api.MapGroup("/proyectos"));
        MapEntorno(api.MapGroup("/proyectos/{proyecto}/entornos/{entorno}"));
        MapUsuarios(api.MapGroup("/usuarios"));
        api.MapGet("/auditoria", (ClaimsPrincipal yo, long? anterioresA, ConsultarAuditoria casos, CancellationToken ct) => casos.ListarAsync(yo.Id(), anterioresA, ct));
    }

    private static void MapSesion(RouteGroupBuilder grupo)
    {
        grupo.MapPost("/", async (Credencial c, HttpContext http, Sesiones casos, IHostEnvironment entorno) =>
        {
            if (await casos.IniciarAsync(c.Usuario, c.Password, http.RequestAborted) is not { } sesion)
                return Results.Problem("Usuario o contraseña incorrectos, o cuenta bloqueada temporalmente.", statusCode: StatusCodes.Status401Unauthorized);
            http.Response.Cookies.Append(Esquemas.Cookie, sesion.Valor, OpcionesCookie(entorno, Sesion.Vigencia));
            return Results.Ok(Ver(sesion.Usuario));
        }).AllowAnonymous().RequireRateLimiting(LimiteLogin);

        grupo.MapGet("/", async (ClaimsPrincipal yo, Acceso acceso, CancellationToken ct) => Ver(await acceso.UsuarioAsync(yo.Id(), ct)));

        grupo.MapDelete("/", async (HttpContext http, Sesiones casos, IHostEnvironment entorno) =>
        {
            await casos.CerrarAsync(http.Request.Cookies[Esquemas.Cookie]!, http.RequestAborted);
            http.Response.Cookies.Delete(Esquemas.Cookie, OpcionesCookie(entorno, null));
            return Results.NoContent();
        });

        grupo.MapPost("/password", async (CambioPassword c, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
        {
            await casos.CambiarMiPasswordAsync(yo.Id(), c.Actual, c.Nueva, ct);
            return Results.NoContent();
        }).RequireRateLimiting(LimiteLogin);
    }

    private static void MapProyectos(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/", (ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) => casos.ListarAsync(yo.Id(), ct));
        grupo.MapPost("/", async (NuevoProyecto p, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
        {
            var creado = await casos.CrearAsync(yo.Id(), p.Clave, p.Nombre, ct);
            return Results.Created($"/api/proyectos/{creado.Clave}", creado);
        });
        grupo.MapDelete("/{proyecto}", async (string proyecto, string? confirmar, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
        {
            await casos.BorrarAsync(yo.Id(), proyecto, confirmar, ct);
            return Results.NoContent();
        });
        grupo.MapPost("/{proyecto}/entornos", (string proyecto, NuevoEntorno e, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
            casos.AgregarEntornoAsync(yo.Id(), proyecto, e.Nombre, ct));
    }

    private static void MapEntorno(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/config", (string proyecto, string entorno, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
            casos.VerAsync(yo.Id(), proyecto, entorno, ct));
        grupo.MapGet("/versiones", (string proyecto, string entorno, int? anterioresA, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
            casos.HistorialAsync(yo.Id(), proyecto, entorno, anterioresA, ct));
        grupo.MapGet("/versiones/{numero:int}", (string proyecto, string entorno, int numero, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
            casos.VerVersionAsync(yo.Id(), proyecto, entorno, numero, ct));
        grupo.MapPost("/versiones", async (string proyecto, string entorno, Publicacion p, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
            new { Version = await casos.PublicarAsync(yo.Id(), proyecto, entorno, p.VersionEsperada, p.Cambios, p.Comentario, ct) });
        grupo.MapPost("/versiones/{numero:int}/revertir", async (string proyecto, string entorno, int numero, Reversion r, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
            new { Version = await casos.RevertirAsync(yo.Id(), proyecto, entorno, numero, r.VersionEsperada, r.Comentario, ct) });
        grupo.MapPost("/secretos/revelar", async (string proyecto, string entorno, Revelacion r, HttpContext http, GestionConfiguracion casos) =>
        {
            var valor = await casos.RevelarAsync(http.User.Id(), proyecto, entorno, r.Clave, http.RequestAborted);
            return new { Valor = valor };
        });

        grupo.MapGet("/keys", async (string proyecto, string entorno, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
            (await casos.ListarAsync(yo.Id(), proyecto, entorno, ct)).Select(Ver));
        grupo.MapPost("/keys", async (string proyecto, string entorno, NuevaKey k, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
        {
            var (key, valor) = await casos.CrearAsync(yo.Id(), proyecto, entorno, k.Nombre, k.Dias, ct);
            return new { Key = Ver(key), Valor = valor };
        });
        grupo.MapDelete("/keys/{id:guid}", async (string proyecto, string entorno, Guid id, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
        {
            await casos.RevocarAsync(yo.Id(), proyecto, entorno, id, ct);
            return Results.NoContent();
        });
    }

    private static void MapUsuarios(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/", (ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) => casos.ListarAsync(yo.Id(), ct));
        grupo.MapPost("/", async (NuevoUsuario u, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
            new { Id = await casos.CrearAsync(yo.Id(), u.Nombre, u.Password, u.EsAdmin, ct) });
        grupo.MapPut("/{id:guid}", async (Guid id, EstadoUsuario u, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
        {
            await casos.ModificarAsync(yo.Id(), id, u.EsAdmin, u.Activo, u.Password, ct);
            return Results.NoContent();
        });
        grupo.MapPut("/{id:guid}/permisos", async (Guid id, NuevoPermiso p, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
        {
            await casos.ConcederAsync(yo.Id(), id, p.Proyecto, p.Entorno, p.Nivel, ct);
            return Results.NoContent();
        });
    }

    private static object Ver(Usuario u) => new { u.Nombre, u.EsAdmin };
    private static object Ver(ApiKey k) => new { k.Id, k.Nombre, k.Pista, k.Autor, k.FechaCreado, k.Expira, k.RevocadaEn, k.UltimoUso }; // Sin el hash.

    private static CookieOptions OpcionesCookie(IHostEnvironment entorno, TimeSpan? vigencia) => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = !entorno.IsDevelopment(), Path = "/", MaxAge = vigencia
    };
}
