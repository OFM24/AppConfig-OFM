# AppConfig-OFM

Gestor centralizado de configuración, secretos y feature flags para tus aplicaciones. ASP.NET Core 9 y MySQL 8, con panel web, SDK para .NET y CLI.

- **Herencia:** el entorno `base` define los valores comunes; `dev`, `staging`, `prod` y los que añadas solo guardan lo que cambia.
- **Versiones inmutables:** cada publicación es una versión nueva con autor, fecha y comentario. Volver atrás publica otra versión con el contenido antiguo.
- **Secretos cifrados** con AES-256-GCM y una clave maestra que nunca está en la base de datos.
- **Cambios en caliente** por Server-Sent Events, y sondeo ligero con `ETag`.
- **Permisos por entorno** para las personas y API keys de solo lectura para las aplicaciones.

## Puesta en marcha

1. Copia `.env.example` a `.env` y rellénalo. Guarda una copia de `APPCONFIG_CLAVE_MAESTRA` en otro sitio: sin ella los secretos no se pueden recuperar.
2. Ejecuta `docker compose up -d --build`.
3. Abre <http://localhost:8080> y entra con `APPCONFIG_ADMIN_USER` y `APPCONFIG_ADMIN_PASSWORD`.

Para desarrollar, arranca solo la base de datos (`docker compose up -d mysql`), define estas variables y ejecuta `dotnet run --project src/AppConfig.Api` (PowerShell):

```powershell
$env:ConnectionStrings__AppConfig = "Server=127.0.0.1;Port=3309;Database=appconfig;User ID=appconfig;Password=<contraseña>"
$env:AppConfig__ClaveMaestra = "<32 bytes en base64>"
$env:APPCONFIG_ADMIN_USER = "admin"
$env:APPCONFIG_ADMIN_PASSWORD = "<mínimo 12 caracteres>"
```

## Consumir la configuración

Crea una API key en el panel (proyecto → entorno → API keys). Cada una lee un único entorno.

### .NET

Referencia `src/AppConfig.Sdk` (.NET 8 o posterior):

```csharp
builder.Configuration.AddAppConfig(o =>
{
    o.Url = "https://config.example.com";
    o.ApiKey = Environment.GetEnvironmentVariable("APPCONFIG_KEY")!;
    o.Opcional = true; // Arranca aunque AppConfig no responda.
});
```

Los valores aparecen en `IConfiguration` y los flags en `FeatureFlags:<nombre>`. Para ver los cambios sin reiniciar, usa `IOptionsMonitor<T>` o `IOptionsSnapshot<T>`: `IOptions<T>` se queda con el valor inicial. Si AppConfig se cae, la aplicación sigue con los últimos valores.

### Otros lenguajes: CLI

Con `APPCONFIG_URL` y `APPCONFIG_KEY` definidas (`dotnet run --project src/AppConfig.Cli -- <orden>`, o instálala como herramienta con `dotnet pack`):

```bash
appconfig run -- node server.js     # Con los valores como variables de entorno
appconfig export --format json
eval "$(appconfig export)"
appconfig get Smtp:Host
```

`Smtp:Host` pasa a la variable `Smtp__Host`; los puntos y guiones, a `_`.

### HTTP

```bash
curl -H "X-Api-Key: $APPCONFIG_KEY" https://config.example.com/api/v1/config
# ETag: "…"
# {"proyecto":"tienda","entorno":"prod","valores":{"Smtp:Host":"smtp.example.com","Reintentos":3},"flags":{"nuevo-checkout":true}}
```

- Repite la petición con `If-None-Match: <etag>`: responde `304` sin cuerpo si nada ha cambiado.
- `GET /api/v1/config/stream` mantiene abierta una conexión SSE y envía `event: cambio` con el nuevo `etag` al conectar y en cada cambio. No incluye los valores.

## Arquitectura

Hexagonal con DDD: las dependencias van siempre hacia el dominio.

| Proyecto | Contenido | Depende de |
| --- | --- | --- |
| `AppConfig.Domain` | Agregados (`Proyecto`, `Configuracion`, `Usuario`, `ApiKey`), reglas de herencia y versiones, puertos de persistencia | Nada |
| `AppConfig.Application` | Casos de uso, autorización y puertos de cifrado, contraseñas y avisos | `Domain` |
| `AppConfig.MySql` | Adaptador de persistencia: EF Core y scripts SQL | `Domain` |
| `AppConfig.Api` | Entrada web, panel (`wwwroot`) y `Adaptadores` de cifrado, contraseñas y avisos | Todos los anteriores |
| `AppConfig.Sdk`, `AppConfig.Cli` | Clientes; solo conocen la API HTTP | — |

Unos tests fallan si el dominio o los casos de uso pasan a depender de la base de datos o de la web.

## API de gestión

La usa el panel. Necesita la cookie de `POST /api/sesion` y, salvo en los `GET`, la cabecera `X-Requested-With`.

| Ruta | Uso |
| --- | --- |
| `POST`, `GET`, `DELETE /api/sesion`; `POST /api/sesion/password` | Entrar, quién soy, salir y cambiar la contraseña |
| `GET`, `POST /api/proyectos`; `DELETE /api/proyectos/{p}?confirmar={p}` | Proyectos |
| `POST /api/proyectos/{p}/entornos` | Añadir un entorno |
| `GET /api/proyectos/{p}/entornos/{e}/config` | Valores efectivos, con los secretos ocultos |
| `GET`, `POST …/{e}/versiones`; `GET …/versiones/{n}` | Historial, publicar y ver los cambios de una versión |
| `POST …/versiones/{n}/revertir` | Volver a una versión |
| `POST …/{e}/secretos/revelar` | Ver un secreto (queda auditado) |
| `GET`, `POST …/{e}/keys`; `DELETE …/keys/{id}` | API keys |
| `GET`, `POST /api/usuarios`; `PUT /api/usuarios/{id}`; `PUT …/{id}/permisos` | Usuarios y permisos |
| `GET /api/auditoria` | Quién hizo qué y cuándo |
| `/health`, `/health/live` | Estado con la base de datos, y solo del proceso |

Al publicar se envía `versionEsperada`: si alguien se ha adelantado, responde `409` en lugar de pisar su cambio.

## Permisos

| | Lector | Editor | Administrador |
| --- | --- | --- | --- |
| Ver valores e historial | Sí | Sí | Sí |
| Publicar, volver atrás y ver los secretos de ese entorno | No | Sí | Sí |
| API keys, proyectos, usuarios y auditoría | No | No | Sí |

Los permisos son por entorno, y `base` es uno más: quien lo edita afecta a todos. Un editor de `dev` ve las claves heredadas, pero no puede revelar los secretos de `base`.

## Producción

- **HTTPS:** pon delante un proxy con TLS. Fuera de Development la cookie es `Secure`, así que por HTTP solo se puede entrar desde `localhost`. Añade la IP o red del proxy a `AppConfig:Proxies`; si no, todos los usuarios comparten su límite de inicios de sesión.
- **Clave maestra:** también se puede montar como fichero en `/run/secrets/AppConfig__ClaveMaestra`. Para cambiarla, pon la nueva en `AppConfig:ClaveMaestra` y la antigua en `AppConfig:ClavesAnteriores:0`. Lo ya cifrado sigue necesitando la antigua, incluido el historial.
- **Copias de seguridad:** haz copia de MySQL y, por separado, de la clave maestra.
- **Varias instancias:** funcionan sin nada más. Un cambio hecho en otra instancia tarda como mucho 15 segundos en llegar por SSE. El límite de inicios de sesión es por instancia.
- **.NET 9 está fuera de soporte.** Conviene migrar a .NET 10 antes de publicar.

## Desplegar con ZeroDeployer

Arranca aquí solo la base de datos (`docker compose up -d mysql`) y deja que [ZeroDeployer-OFM](https://github.com/OFM24/ZeroDeployer-OFM) despliegue la API: su `aplicaciones.example.json` ya la incluye. La contraseña de MySQL es la de `.env`; la clave maestra y el administrador van en `aplicaciones.json`.

SSO-OFM lee sus ajustes de aquí. Su README indica qué valores publicar.

## Límites conocidos

- Un entorno no puede eliminar una clave heredada, solo darle otro valor.
- Un entorno no se puede borrar por separado, solo el proyecto entero.
- Los flags son interruptores: no hay porcentajes ni segmentos de usuarios.
- Los usuarios son propios; no está conectado a SSO-OFM.

## Tests

`dotnet test tests/AppConfig.Tests` no necesita nada más. `tests/AppConfig.Api.Tests` usa Docker; para usar otro servidor, define `APPCONFIG_TEST_MYSQL` con una cadena de conexión sin base de datos.
