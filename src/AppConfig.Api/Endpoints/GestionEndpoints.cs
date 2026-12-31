using System.Security.Claims;
using AppConfig.Api.Seguridad;
using AppConfig.Application;
using AppConfig.Domain;
using QRCoder;

namespace AppConfig.Api.Endpoints;

/// <summary>API del panel, para personas con sesión. Los permisos los comprueban los casos de uso.</summary>
public static class GestionEndpoints
{
    public const string LimiteLogin = "login";

    public sealed record SesionVisible(string Nombre, bool EsAdmin, bool SegundoFactor, bool Sso, bool ConPassword);

    public sealed record KeyVisible(
        Guid Id,
        string Nombre,
        string Pista,
        Alcance Alcance,
        string? Limite,
        string Autor,
        DateTime FechaCreado,
        DateTime? Expira,
        DateTime? RevocadaEn,
        DateTime? UltimoUso
    );

    private record Codigo(string Valor);

    private record Proteccion(bool Protegido);

    private record CambioReglas(int VersionEsperada, List<Regla> Reglas);

    private record Copia(string De, int VersionEsperada, List<string> Claves, string? Comentario = null);

    private record Credencial(string Usuario, string Password);

    private record CambioPassword(string Actual, string Nueva);

    private record NuevoProyecto(string Clave, string Nombre);

    private record NuevoEntorno(string Nombre);

    private record Publicacion(int VersionEsperada, List<CambioPedido> Cambios, string? Comentario = null);

    private record Reversion(int VersionEsperada, string? Comentario = null);

    private record Revelacion(string Clave);

    private record NuevaKey(string Nombre, int? Dias = null, Alcance Alcance = Alcance.Lectura, string? Limite = null);

    private record NuevoUsuario(string Nombre, string Password, bool EsAdmin = false);

    private record EstadoUsuario(bool EsAdmin, bool Activo, string? Password = null);

    private record NuevoPermiso(string Proyecto, string Entorno, Nivel? Nivel = null);

    public static void MapGestion(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization(Esquemas.Sesion);
        // Un formulario de otro sitio no puede enviar cabeceras propias: evita CSRF con la cookie de sesión.
        api.AddEndpointFilter(
            async (contexto, siguiente) =>
                HttpMethods.IsGet(contexto.HttpContext.Request.Method)
                || contexto.HttpContext.Request.Headers.ContainsKey("X-Requested-With")
                    ? await siguiente(contexto)
                    : Results.Problem("Falta la cabecera X-Requested-With.", statusCode: StatusCodes.Status400BadRequest)
        );

        MapSesion(api.MapGroup("/sesion"));
        MapProyectos(api.MapGroup("/proyectos"));
        MapEntorno(api.MapGroup("/proyectos/{proyecto}/entornos/{entorno}"));
        MapPropuestas(api.MapGroup("/proyectos/{proyecto}/entornos/{entorno}/propuestas"));
        MapCuenta(api.MapGroup("/cuenta"));
        MapUsuarios(api.MapGroup("/usuarios"));
        api.MapGet("/avisos", (ClaimsPrincipal yo, Avisos casos, CancellationToken ct) => casos.VerAsync(yo.Id(), ct));
        api.MapGet("/auditoria", (ClaimsPrincipal yo, long? anterioresA, ConsultarAuditoria casos, CancellationToken ct) =>
            casos.ListarAsync(yo.Id(), anterioresA, ct)
        );
    }

    private static void MapSesion(RouteGroupBuilder grupo)
    {
        grupo
            .MapPost("/", async (Credencial c, HttpContext http, Sesiones casos) =>
                Conceder(
                    http,
                    await casos.IniciarAsync(c.Usuario, c.Password, Galletas.Navegador(http), http.RequestAborted),
                    "Usuario o contraseña incorrectos, o acceso bloqueado temporalmente."
                )
            )
            .AllowAnonymous()
            .RequireRateLimiting(LimiteLogin);
        grupo
            .MapPost("/codigo", async (Codigo c, HttpContext http, Sesiones casos) =>
                Conceder(
                    http,
                    await casos.ConfirmarAsync(Galletas.PendienteDe(http) ?? "", c.Valor, Galletas.Navegador(http), http.RequestAborted),
                    "El código no es correcto o ha pasado demasiado tiempo. Si se repite, vuelve a entrar."
                )
            )
            .AllowAnonymous()
            .RequireRateLimiting(LimiteLogin);

        grupo.MapGet("/", async (ClaimsPrincipal yo, Acceso acceso, CancellationToken ct) => Ver(await acceso.UsuarioAsync(yo.Id(), ct)));

        grupo.MapDelete("/", async (HttpContext http, Sesiones casos) =>
        {
            await casos.CerrarAsync(http.Request.Cookies[Esquemas.Cookie]!, http.RequestAborted);
            Galletas.QuitarSesion(http);
            return Results.NoContent();
        });

        grupo
            .MapPost("/password", async (CambioPassword c, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
            {
                await casos.CambiarMiPasswordAsync(yo.Id(), c.Actual, c.Nueva, ct);
                return Results.NoContent();
            })
            .RequireRateLimiting(LimiteLogin);
    }

    private static IResult Conceder(HttpContext http, AccesoConcedido? acceso, string error)
    {
        if (acceso is null)
            return Results.Problem(error, statusCode: StatusCodes.Status401Unauthorized);
        Galletas.Poner(http, acceso);
        return Results.Ok(acceso.Pendiente ? new { CodigoPendiente = true } : (object)Ver(acceso.Usuario));
    }

    private static void MapCuenta(RouteGroupBuilder grupo)
    {
        grupo.MapPost("/2fa", async (ClaimsPrincipal yo, SegundoFactor casos, CancellationToken ct) =>
        {
            var (usuario, secreto) = await casos.PrepararAsync(yo.Id(), ct);
            var uri = $"otpauth://totp/AppConfig:{Uri.EscapeDataString(usuario)}?secret={secreto}&issuer=AppConfig";
            using var qr = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
            // Una fila de unos y ceros por línea: el panel lo dibuja sin insertar HTML.
            return new
            {
                Secreto = secreto,
                Uri = uri,
                Qr = qr.ModuleMatrix.Select(f => string.Concat(f.Cast<bool>().Select(b => b ? '1' : '0'))),
            };
        });
        grupo
            .MapPost("/2fa/activar", async (Codigo c, ClaimsPrincipal yo, SegundoFactor casos, CancellationToken ct) =>
                new { Recuperacion = await casos.ActivarAsync(yo.Id(), c.Valor, ct) }
            )
            .RequireRateLimiting(LimiteLogin);
        grupo
            .MapPost("/2fa/quitar", async (Codigo c, ClaimsPrincipal yo, SegundoFactor casos, CancellationToken ct) =>
            {
                await casos.QuitarAsync(yo.Id(), c.Valor, ct);
                return Results.NoContent();
            })
            .RequireRateLimiting(LimiteLogin);
        grupo.MapDelete("/sso", async (ClaimsPrincipal yo, VinculoSso casos, CancellationToken ct) =>
        {
            await casos.DesvincularAsync(yo.Id(), ct);
            return Results.NoContent();
        });
    }

    private static void MapPropuestas(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/", (string proyecto, string entorno, ClaimsPrincipal yo, GestionPropuestas casos, CancellationToken ct) =>
            casos.ListarAsync(yo.Id(), proyecto, entorno, ct)
        );
        grupo.MapPost(
            "/{id:guid}/aprobar",
            async (string proyecto, string entorno, Guid id, ClaimsPrincipal yo, GestionPropuestas casos, CancellationToken ct) =>
                new { Version = await casos.AprobarAsync(yo.Id(), proyecto, entorno, id, ct) }
        );
        grupo.MapPost(
            "/{id:guid}/rechazar",
            async (string proyecto, string entorno, Guid id, ClaimsPrincipal yo, GestionPropuestas casos, CancellationToken ct) =>
            {
                await casos.RechazarAsync(yo.Id(), proyecto, entorno, id, ct);
                return Results.NoContent();
            }
        );
    }

    private static void MapProyectos(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/", (ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) => casos.ListarAsync(yo.Id(), ct));
        grupo.MapPost("/", async (NuevoProyecto p, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
        {
            var creado = await casos.CrearAsync(yo.Id(), p.Clave, p.Nombre, ct);
            return Results.Created($"/api/proyectos/{creado.Clave}", creado);
        });
        grupo.MapDelete(
            "/{proyecto}",
            async (string proyecto, string? confirmar, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
            {
                await casos.BorrarAsync(yo.Id(), proyecto, confirmar, ct);
                return Results.NoContent();
            }
        );
        grupo.MapPost(
            "/{proyecto}/entornos",
            (string proyecto, NuevoEntorno e, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
                casos.AgregarEntornoAsync(yo.Id(), proyecto, e.Nombre, ct)
        );
        grupo.MapPut(
            "/{proyecto}/entornos/{entorno}/proteccion",
            (string proyecto, string entorno, Proteccion p, ClaimsPrincipal yo, GestionProyectos casos, CancellationToken ct) =>
                casos.ProtegerAsync(yo.Id(), proyecto, entorno, p.Protegido, ct)
        );
        grupo.MapGet("/{proyecto}/reglas", (string proyecto, ClaimsPrincipal yo, GestionReglas casos, CancellationToken ct) =>
            casos.VerAsync(yo.Id(), proyecto, ct)
        );
        grupo.MapPut(
            "/{proyecto}/reglas",
            (string proyecto, CambioReglas c, ClaimsPrincipal yo, GestionReglas casos, CancellationToken ct) =>
                casos.CambiarAsync(yo.Id(), proyecto, c.VersionEsperada, c.Reglas, ct)
        );
        grupo.MapGet(
            "/{proyecto}/comparar",
            (string proyecto, string de, string a, ClaimsPrincipal yo, CompararEntornos casos, CancellationToken ct) =>
                casos.CompararAsync(yo.Id(), proyecto, de, a, ct)
        );
    }

    private static void MapEntorno(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/config", (string proyecto, string entorno, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
            casos.VerAsync(yo.Id(), proyecto, entorno, ct)
        );
        grupo.MapGet(
            "/versiones",
            (string proyecto, string entorno, int? anterioresA, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
                casos.HistorialAsync(yo.Id(), proyecto, entorno, anterioresA, ct)
        );
        grupo.MapGet(
            "/versiones/{numero:int}",
            (string proyecto, string entorno, int numero, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
                casos.VerVersionAsync(yo.Id(), proyecto, entorno, numero, ct)
        );
        grupo.MapPost(
            "/versiones",
            async (string proyecto, string entorno, Publicacion p, ClaimsPrincipal yo, GestionConfiguracion casos, CancellationToken ct) =>
                await casos.PublicarAsync(yo.Id(), proyecto, entorno, p.VersionEsperada, p.Cambios, p.Comentario, ct)
        );
        grupo.MapPost(
            "/copiar",
            async (string proyecto, string entorno, Copia c, ClaimsPrincipal yo, CompararEntornos casos, CancellationToken ct) =>
                await casos.CopiarAsync(yo.Id(), proyecto, c.De, entorno, c.Claves, c.VersionEsperada, c.Comentario, ct)
        );
        grupo.MapPost(
            "/versiones/{numero:int}/revertir",
            async (
                string proyecto,
                string entorno,
                int numero,
                Reversion r,
                ClaimsPrincipal yo,
                GestionConfiguracion casos,
                CancellationToken ct
            ) => await casos.RevertirAsync(yo.Id(), proyecto, entorno, numero, r.VersionEsperada, r.Comentario, ct)
        );
        grupo.MapPost(
            "/secretos/revelar",
            async (string proyecto, string entorno, Revelacion r, HttpContext http, GestionConfiguracion casos) =>
            {
                var valor = await casos.RevelarAsync(http.User.Id(), proyecto, entorno, r.Clave, http.RequestAborted);
                return new { Valor = valor };
            }
        );

        grupo.MapGet("/keys", async (string proyecto, string entorno, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
            (await casos.ListarAsync(yo.Id(), proyecto, entorno, ct)).Select(Ver)
        );
        grupo.MapPost(
            "/keys",
            async (string proyecto, string entorno, NuevaKey k, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
            {
                var (key, valor) = await casos.CrearAsync(yo.Id(), proyecto, entorno, k.Nombre, k.Dias, k.Alcance, k.Limite, ct);
                return new { Key = Ver(key), Valor = valor };
            }
        );
        grupo.MapGet("/lecturas", async (string proyecto, string entorno, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
            await casos.LecturasAsync(yo.Id(), proyecto, entorno, ct)
        );
        grupo.MapDelete(
            "/keys/{id:guid}",
            async (string proyecto, string entorno, Guid id, ClaimsPrincipal yo, GestionApiKeys casos, CancellationToken ct) =>
            {
                await casos.RevocarAsync(yo.Id(), proyecto, entorno, id, ct);
                return Results.NoContent();
            }
        );
    }

    private static void MapUsuarios(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/", (ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) => casos.ListarAsync(yo.Id(), ct));
        grupo.MapPost("/", async (NuevoUsuario u, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
            new { Id = await casos.CrearAsync(yo.Id(), u.Nombre, u.Password, u.EsAdmin, ct) }
        );
        grupo.MapPut("/{id:guid}", async (Guid id, EstadoUsuario u, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
        {
            await casos.ModificarAsync(yo.Id(), id, u.EsAdmin, u.Activo, u.Password, ct);
            return Results.NoContent();
        });
        grupo.MapDelete("/{id:guid}/2fa", async (Guid id, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
        {
            await casos.RestablecerSegundoFactorAsync(yo.Id(), id, ct);
            return Results.NoContent();
        });
        grupo.MapPut(
            "/{id:guid}/permisos",
            async (Guid id, NuevoPermiso p, ClaimsPrincipal yo, GestionUsuarios casos, CancellationToken ct) =>
            {
                await casos.ConcederAsync(yo.Id(), id, p.Proyecto, p.Entorno, p.Nivel, ct);
                return Results.NoContent();
            }
        );
    }

    private static SesionVisible Ver(Usuario u) =>
        new(u.Nombre, u.EsAdmin, u.TieneSegundoFactor, u.SsoId is not null, u.PasswordHash.Length > 0);

    private static KeyVisible Ver(ApiKey k) =>
        new(k.Id, k.Nombre, k.Pista, k.Alcance, k.Limite, k.Autor, k.FechaCreado, k.Expira, k.RevocadaEn, k.UltimoUso); // Sin el hash.
}
