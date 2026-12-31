# AppConfig-OFM

Gestor centralizado de configuración, secretos y feature flags para tus aplicaciones. ASP.NET Core 10 y MySQL 8.4, con panel web, SDK para .NET y CLI.

- **Herencia:** el entorno `base` define los valores comunes; `dev`, `staging`, `prod` y los que añadas solo guardan lo que cambia.
- **Versiones inmutables:** cada publicación es una versión nueva con autor, fecha y comentario. Volver atrás publica otra versión con el contenido antiguo.
- **Secretos cifrados** con AES-256-GCM y una clave maestra que nunca está en la base de datos.
- **Cambios en caliente** por Server-Sent Events, y sondeo ligero con `ETag`.
- **Publicación segura:** reglas por clave, aprobación de otra persona en los entornos que elijas, y comparación entre entornos.
- **Referencias:** `Server=${Db:Host}` usa el valor que tenga `Db:Host` en cada entorno.
- **Flags** para todos, por porcentaje o por usuario, con el protocolo estándar de OpenFeature.
- **Permisos por entorno** para las personas, segundo factor y SSO; API keys de lectura, escritura o solo flags para las aplicaciones.
- **Copias de seguridad** automáticas, cifradas y comprobadas.

## Puesta en marcha

1. Copia `.env.example` a `.env` y rellénalo. Guarda una copia de `APPCONFIG_CLAVE_MAESTRA` y de `COPIA_CLAVE` en otro sitio: sin la primera no se pueden recuperar los secretos, y sin la segunda, las copias.
2. Ejecuta `docker compose up -d --build`.
3. Abre <http://localhost:8080> y entra con `APPCONFIG_ADMIN_USER` y `APPCONFIG_ADMIN_PASSWORD`.

Para desarrollar, arranca solo la base de datos (`docker compose up -d mysql`), define estas variables y ejecuta `dotnet run --project src/AppConfig.Api` (PowerShell):

```powershell
$env:ConnectionStrings__AppConfig = "Server=127.0.0.1;Port=3309;Database=appconfig;User ID=appconfig;Password=<contraseña>"
$env:AppConfig__ClaveMaestra = "<32 bytes en base64>"
$env:APPCONFIG_ADMIN_USER = "admin"
$env:APPCONFIG_ADMIN_PASSWORD = "<mínimo 12 caracteres>"
```

El panel está en `web` (React, TypeScript y Vite, con los componentes de [UI-OFM](https://github.com/OFM24/UI-OFM) incluidos en `web/vendor`). `docker compose` lo compila solo; para desarrollarlo, con la API en marcha:

```bash
cd web && npm ci
API=http://localhost:5000 npm run dev   # La dirección que muestre «dotnet run»; sin API, http://localhost:8080
npm run build                           # O déjalo compilado para que lo sirva la propia API
```

## Consumir la configuración

Crea una API key en el panel (proyecto → entorno → API keys). Cada una sirve para un único entorno:

| Permite | Para |
| --- | --- |
| Leer todo | La aplicación: valores, secretos y flags |
| Solo publicar | Una CI, por ejemplo. No puede leer nada. Se puede limitar a una clave y las que cuelgan de ella |
| Solo flags | Evaluar flags con OpenFeature, sin recibir valores ni secretos |

El panel, el registro del servidor y el SDK avisan cuando a una key le quedan 30 días o menos.

### .NET

Referencia `src/AppConfig.Sdk` (.NET 8 o posterior):

```csharp
builder.Configuration.AddAppConfig(o =>
{
    o.Url = "https://config.example.com";
    o.ApiKey = Environment.GetEnvironmentVariable("APPCONFIG_KEY")!;
    o.CopiaLocal = "/datos/appconfig.copia"; // Si AppConfig no responde al arrancar, usa la última configuración.
    o.AlCaducarPronto = fecha => Console.WriteLine($"La API key caduca el {fecha:d}");
});
```

Los valores aparecen en `IConfiguration` y los flags en `FeatureFlags:<nombre>`. Para ver los cambios sin reiniciar, usa `IOptionsMonitor<T>` o `IOptionsSnapshot<T>`: `IOptions<T>` se queda con el valor inicial. Si AppConfig se cae, la aplicación sigue con los últimos valores.

La copia local se cifra con una clave derivada de la API key, y no se usa si la key está revocada o caducada. En un contenedor, guárdala en un volumen. Con `o.Opcional = true` la aplicación arranca aunque no haya ni conexión ni copia.

### Otros lenguajes: CLI

Con `APPCONFIG_URL` y `APPCONFIG_KEY` definidas (`dotnet run --project src/AppConfig.Cli -- <orden>`, o instálala como herramienta con `dotnet pack`):

```bash
appconfig run -- node server.js     # Con los valores como variables de entorno
appconfig export --format json
eval "$(appconfig export)"
appconfig get Smtp:Host

# Con una API key de escritura
appconfig set Web:Version 1.4.0 --comentario "Despliegue 1.4.0"
printf '%s' "$TOKEN" | appconfig set Web:Token --stdin --tipo Secreto
appconfig unset Web:Token
```

Con `APPCONFIG_COPIA=<fichero>` guarda y usa una copia local como la del SDK.

`Smtp:Host` pasa a la variable `Smtp__Host`; los puntos y guiones, a `_`.

### HTTP

```bash
curl -H "X-Api-Key: $APPCONFIG_KEY" https://config.example.com/api/v1/config
# ETag: "…"
# {"proyecto":"tienda","entorno":"prod","valores":{"Smtp:Host":"smtp.example.com","Reintentos":3},"flags":{"nuevo-checkout":true}}
```

- Repite la petición con `If-None-Match: <etag>`: responde `304` sin cuerpo si nada ha cambiado.
- `GET /api/v1/config/stream` mantiene abierta una conexión SSE y envía `event: cambio` con el nuevo `etag` al conectar y en cada cambio. No incluye los valores.
- `POST /api/v1/config` publica con una key de escritura: `{"cambios":[{"clave":"Web:Version","tipo":"Texto","valor":"1.4.0"}],"comentario":"…"}`. Si el entorno exige aprobación, devuelve `propuesta` en lugar de publicar.
- La cabecera `X-AppConfig-Key-Expira` dice cuándo caduca la key.

### Flags con OpenFeature

Un flag puede ser un interruptor o activarse solo para un porcentaje de usuarios, para una lista o para quienes cumplan una regla (`plan=pro`). Cada usuario recibe siempre la misma respuesta, y al subir el porcentaje nadie lo pierde.

Se evalúan con cualquier [cliente de OpenFeature compatible con OFREP](https://openfeature.dev/docs/reference/other-technologies/ofrep/openapi/): la URL de AppConfig y la cabecera `X-Api-Key`. El identificador del usuario va en `targetingKey`. Desde un navegador, pasa por tu servidor: la API no admite otros orígenes y la key quedaría a la vista.

`/api/v1/config`, el SDK y el CLI no saben qué usuario pregunta, así que reciben estos flags desactivados mientras no sean para todos.

## Publicar cambios

- **Referencias:** `${Clave}` en un texto o secreto se sustituye al entregar la configuración. En el panel se ve sin resolver, para no mostrar secretos. `$${Clave}` se deja escrito tal cual. No se puede publicar una referencia rota o circular.
- **Excluir:** un entorno puede quitar una clave que hereda de `base`.
- **Reglas** (administradores): clave obligatoria, rango, valores admitidos o esquema JSON. No se puede publicar lo que las incumpla; los problemas que ya existieran se muestran, pero no bloquean otros entornos.
- **Aprobación:** en cada entorno se puede exigir que otra persona apruebe los cambios. Al activarla en uno, se activa también en `base`, que le afecta. Viene desactivada y necesita al menos dos personas que puedan publicar allí: mientras esté activa, no se admite ningún cambio de permisos o de usuarios que deje a menos de dos.
- **Comparar:** muestra en qué se diferencian dos entornos y copia lo que elijas. Copiar un secreto exige poder verlo en el origen.

## Arquitectura

Hexagonal con DDD: las dependencias van siempre hacia el dominio.

| Proyecto | Contenido | Depende de |
| --- | --- | --- |
| `AppConfig.Domain` | Agregados (`Proyecto`, `Configuracion`, `Propuesta`, `ReglasProyecto`, `Usuario`, `ApiKey`), herencia, referencias, segmentación de flags, puertos de persistencia | Nada |
| `AppConfig.Application` | Casos de uso, autorización y puertos de cifrado, contraseñas y avisos | `Domain` |
| `AppConfig.MySql` | Adaptador de persistencia: EF Core y scripts SQL | `Domain` |
| `AppConfig.Api` | Entrada web y `Adaptadores` de cifrado, contraseñas y avisos. Sirve el panel compilado | Todos los anteriores |
| `web` | Panel en React; solo conoce la API de gestión | — |
| `AppConfig.Sdk`, `AppConfig.Cli` | Clientes; solo conocen la API HTTP | — |

Unos tests fallan si el dominio o los casos de uso pasan a depender de la base de datos o de la web, o si la entrada web usa un repositorio en lugar de un caso de uso.

Cada caso de uso guarda todo junto en una transacción. Las reglas que abarcan varios elementos (los tipos entre la base y los entornos, las reglas por clave y las personas que hacen falta) se comprueban dentro de ella con un bloqueo en MySQL, así que valen también entre instancias.

## API de gestión

La usa el panel. Necesita la cookie de `POST /api/sesion` y, salvo en los `GET`, la cabecera `X-Requested-With`.

| Ruta | Uso |
| --- | --- |
| `POST`, `GET`, `DELETE /api/sesion`; `POST /api/sesion/codigo`, `/password` | Entrar, quién soy, salir, segundo factor y cambiar la contraseña |
| `POST /api/cuenta/2fa`, `…/activar`, `…/quitar`; `DELETE /api/cuenta/sso` | Segundo factor y SSO de mi cuenta |
| `GET /api/sso/entrar`, `/api/sso/vincular` | Entrar con el SSO y vincular mi cuenta |
| `GET /api/avisos` | Propuestas pendientes y API keys que caducan pronto |
| `GET`, `POST /api/proyectos`; `DELETE /api/proyectos/{p}?confirmar={p}` | Proyectos |
| `POST /api/proyectos/{p}/entornos` | Añadir un entorno |
| `GET /api/proyectos/{p}/entornos/{e}/config` | Valores efectivos, con los secretos ocultos |
| `GET`, `POST …/{e}/versiones`; `GET …/versiones/{n}` | Historial, publicar y ver los cambios de una versión |
| `POST …/versiones/{n}/revertir` | Volver a una versión |
| `GET …/{e}/propuestas`; `POST …/propuestas/{id}/aprobar`, `/rechazar` | Revisar cambios |
| `PUT …/{e}/proteccion` | Exigir aprobación |
| `GET /api/proyectos/{p}/comparar?de=&a=`; `POST …/{e}/copiar` | Comparar entornos y copiar cambios |
| `GET`, `PUT /api/proyectos/{p}/reglas` | Reglas por clave |
| `POST …/{e}/secretos/revelar` | Ver un secreto (queda auditado) |
| `GET`, `POST …/{e}/keys`; `DELETE …/keys/{id}`; `GET …/{e}/lecturas` | API keys, y quién ha leído la configuración |
| `GET`, `POST /api/usuarios`; `PUT /api/usuarios/{id}`; `PUT …/{id}/permisos`; `DELETE …/{id}/2fa` | Usuarios, permisos y restablecer el segundo factor |
| `GET /api/auditoria` | Quién hizo qué y cuándo |
| `/health`, `/health/live` | Estado con la base de datos, y solo del proceso |

Al publicar se envía `versionEsperada`: si alguien se ha adelantado, responde `409` en lugar de pisar su cambio. También si, mientras se publicaba, ha cambiado algo de lo que depende: la base, otro entorno que hereda de ella, las reglas o si el entorno exige aprobación.

## Permisos

| | Lector | Editor | Administrador |
| --- | --- | --- | --- |
| Ver valores e historial | Sí | Sí | Sí |
| Publicar, volver atrás y ver los secretos de ese entorno | No | Sí | Sí |
| API keys, proyectos, usuarios y auditoría | No | No | Sí |

Los permisos son por entorno, y `base` es uno más: quien lo edita afecta a todos. Un editor de `dev` ve las claves heredadas, pero no puede revelar los secretos de `base`. Siempre debe quedar al menos un administrador activo.

## Acceso al panel

- **Segundo factor (TOTP):** cada persona lo activa en «Mi cuenta» y recibe 10 códigos de recuperación. Si los pierde, un administrador puede quitárselo.
- **Bloqueo:** 5 fallos bloquean 15 minutos a quien falla (su IP o su navegador), no la cuenta. Quien ya ha entrado antes desde su navegador puede seguir haciéndolo aunque otros prueben contraseñas con su nombre.
- **Auditoría:** quedan registrados los accesos, también los fallidos y los códigos incorrectos al quitar el segundo factor, y en cada entorno qué API key ha leído qué versión, desde qué IP y cuántas veces.

### Con SSO-OFM u otro OpenID Connect

1. Da de alta AppConfig en el SSO como aplicación con secreto, scope `profile` y URL de vuelta `https://config.example.com/api/sso/vuelta`.
2. Define `SSO_AUTORIDAD` (la URL del SSO, igual que su `Issuer`), `SSO_CLIENT_ID` y `SSO_CLIENT_SECRET` en `.env`.
3. Quien ya tenga cuenta la vincula en «Mi cuenta». A los demás se les crea una sin permisos; con `SSO_CREAR_CUENTAS=false`, no se les deja entrar.

Una cuenta nunca se vincula sola por llamarse igual. **Conserva un administrador con contraseña y segundo factor:** SSO-OFM lee su configuración de aquí, y es la forma de entrar si el SSO no funciona. Bloquear a alguien en el SSO no cierra la sesión que ya tenga abierta aquí: desactívalo también en Usuarios.

## Producción

- **HTTPS:** pon delante un proxy con TLS. Fuera de Development la cookie es `Secure`, así que por HTTP solo se puede entrar desde `localhost`. Pon la IP o red del proxy en `APPCONFIG_PROXY` (`AppConfig:Proxies`). Si no, todas las peticiones parecen venir del proxy: comparten límites y bloqueos, la auditoría no sirve para saber desde dónde se accede y el SSO recibe una URL de vuelta con `http`.
- **Clave maestra:** también se puede montar como fichero en `/run/secrets/AppConfig__ClaveMaestra`.
- **Cambiar la clave maestra:**
  1. Pon la nueva en `APPCONFIG_CLAVE_MAESTRA` y la antigua en `APPCONFIG_CLAVE_ANTERIOR`, y ejecuta `docker compose up -d api`.
  2. Ejecuta `docker compose run --rm api recifrar`. Cubre los valores, el historial, las propuestas y los segundos factores, y se puede repetir.
  3. Vacía `APPCONFIG_CLAVE_ANTERIOR` y vuelve a ejecutar `docker compose up -d api`. Guarda la clave antigua mientras conserves copias de seguridad de entonces.
- **Varias instancias:** funcionan sin nada más. Un cambio hecho en otra instancia tarda como mucho 15 segundos en llegar por SSE. El límite de inicios de sesión es por instancia.

## Copias de seguridad

El servicio `copias` hace una al día en `./copias`, cifrada con `COPIA_CLAVE`, y la restaura en una base de datos de prueba antes de darla por buena. Borra las de más de 14 días. Si falta la clave o la última copia buena es demasiado antigua, aparece como `unhealthy` en `docker compose ps`.

Lleva `COPIA_CARPETA` a otra máquina: en el mismo disco no protegen si el disco falla.

```bash
docker compose run --rm copias ahora
docker compose run --rm copias listar
docker compose stop api
docker compose run --rm copias restaurar <fichero> --si   # Guarda antes el estado actual
docker compose start api
```

Los secretos siguen cifrados con la clave maestra que hubiera al hacer la copia.

## Actualizar desde MySQL 8.0

MySQL convierte sus datos a 8.4 al arrancar, **y no se puede volver a 8.0**. Haz antes una copia:

```bash
docker compose exec -T mysql sh -c 'MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysqldump -uroot --single-transaction --databases appconfig' > antes.sql
docker compose up -d --build
```

La API funciona con las dos versiones, así que se pueden actualizar por separado. Los cambios en las tablas solo añaden: la versión anterior de la API sigue funcionando mientras no se usen las funciones nuevas. Después de excluir claves, segmentar flags, exigir aprobación o activar segundos factores, no vuelvas a ella.

## Desplegar con ZeroDeployer

Arranca aquí solo la base de datos y sus copias (`docker compose up -d mysql copias`) y deja que [ZeroDeployer-OFM](https://github.com/OFM24/ZeroDeployer-OFM) despliegue la API: su `aplicaciones.example.json` ya la incluye. La contraseña de MySQL es la de `.env`; la clave maestra y el administrador van en `aplicaciones.json`.

SSO-OFM lee sus ajustes de aquí. Su README indica qué valores publicar.

## Límites conocidos

- Un entorno no se puede borrar por separado, solo el proyecto entero.
- Los flags son de sí o no: no hay variantes con otros valores.
- Un administrador puede dejar de exigir aprobación en un entorno; queda en la auditoría.
- Los avisos solo aparecen en el panel y en el registro del servidor.

## Tests

`dotnet test tests/AppConfig.Tests` no necesita nada más. `tests/AppConfig.Api.Tests` usa Docker; para usar otro servidor, define `APPCONFIG_TEST_MYSQL` con una cadena de conexión sin base de datos.

Los del panel, en `web`: `npm run tipos`, `npm run lint` y `npm test`.

El formato lo ponen `dotnet tool restore && dotnet csharpier format src tests` y, en `web`, `npm run formato`. Para solo comprobarlo: `dotnet csharpier check src tests` y `npm run formato:comprobar`.

El panel toma sus tipos del contrato de la API. Si cambias la API, un test avisa: ejecútalo con `ACTUALIZAR_CONTRATO=1` y después `npm run tipos-api` en `web`.
