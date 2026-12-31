using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppConfig.Sdk;

const string Ayuda = """
    appconfig: lee y publica la configuración de una aplicación.

      appconfig get <clave>                 Escribe un valor
      appconfig export [--format env|json]  Escribe todos los valores (env se puede cargar con: eval "$(appconfig export)")
      appconfig run -- <programa> [args]    Ejecuta un programa con los valores como variables de entorno

      appconfig set <clave> <valor> [--tipo Texto|Numero|Json|Flag] [--comentario <texto>]
      appconfig set <clave> --stdin [--tipo Secreto] [--comentario <texto>]
                                            Publica un valor. Los secretos, solo por la entrada estándar
      appconfig unset <clave> [--comentario <texto>]
                                            Quita un valor

    Necesita las variables de entorno APPCONFIG_URL y APPCONFIG_KEY. Para publicar, la API key debe ser de escritura.
    Con APPCONFIG_COPIA=<fichero> guarda la última configuración, cifrada, y la usa si AppConfig no responde.
    En las variables, "Smtp:Host" se llama Smtp__Host, y los puntos y guiones pasan a "_".
    Los flags aparecen como FeatureFlags:<nombre>.
    """;

Console.OutputEncoding = new System.Text.UTF8Encoding(false); // Sin esto, Windows estropea las tildes al redirigir la salida.

if (args is [] or ["-h" or "--help" or "help"])
{
    Console.WriteLine(Ayuda);
    return 0;
}

try
{
    switch (args)
    {
        case ["get", var clave]:
            if (!(await LeerAsync()).TryGetValue(clave, out var valor))
                return Fallar($"La clave '{clave}' no existe.");
            Console.WriteLine(valor);
            return 0;
        case ["export"] or ["export", "--format", "env"]:
            foreach (var (nombre, v) in Variables(await LeerAsync()))
                Console.Write($"export {nombre}='{v.Replace("'", "'\\''")}'\n");
            return 0;
        case ["export", "--format", "json"]:
            Console.WriteLine(
                JsonSerializer.Serialize(
                    await LeerAsync(),
                    new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }
                )
            );
            return 0;
        case ["run", "--", var programa, .. var argumentos]:
            return await EjecutarAsync(programa, argumentos);
        case ["set", var clave, .. var resto]:
            return await PublicarAsync(clave, resto);
        case ["unset", var clave, .. var resto]:
            return await PublicarAsync(clave, resto, quitar: true);
        default:
            return Fallar("Orden no reconocida. Usa: appconfig --help");
    }
}
catch (Exception ex)
    when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.ComponentModel.Win32Exception)
{
    return Fallar(
        (ex as HttpRequestException)?.StatusCode switch
        {
            System.Net.HttpStatusCode.Unauthorized => "La API key no es válida, ha caducado o está revocada.",
            System.Net.HttpStatusCode.Forbidden => "La API key no tiene permiso para esto.",
            _ => ex.Message,
        }
    );
}

static async Task<SortedDictionary<string, string?>> LeerAsync()
{
    var (url, key) = Conexion();
    var copia = Environment.GetEnvironmentVariable("APPCONFIG_COPIA");
    using var cliente = new AppConfigCliente(url, key);
    Instantanea configuracion;
    try
    {
        configuracion = (await cliente.ObtenerAsync())!;
        if (cliente.KeyExpira is { } expira && expira - DateTimeOffset.UtcNow <= TimeSpan.FromDays(30))
            Console.Error.WriteLine($"Aviso: la API key caduca el {expira:yyyy-MM-dd}.");
        if (!string.IsNullOrEmpty(copia))
            try
            {
                CopiaLocal.Guardar(copia, key, configuracion);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Aviso: no se ha podido guardar la copia local: {ex.Message}");
            }
    }
    catch (Exception ex) when (!string.IsNullOrEmpty(copia) && CopiaLocal.Sustituye(ex) && CopiaLocal.Leer(copia, key) is not null)
    {
        Console.Error.WriteLine($"Aviso: AppConfig no responde ({ex.Message}). Se usa la copia local.");
        configuracion = CopiaLocal.Leer(copia, key)!;
    }
    var todo = new SortedDictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    foreach (var (clave, valor) in configuracion.Valores)
        todo[clave] = valor;
    foreach (var (clave, activo) in configuracion.Flags)
        todo["FeatureFlags:" + clave] = activo ? "true" : "false";
    return todo;
}

static (Uri Url, string Key) Conexion() =>
    Uri.TryCreate(Environment.GetEnvironmentVariable("APPCONFIG_URL"), UriKind.Absolute, out var url)
    && Environment.GetEnvironmentVariable("APPCONFIG_KEY") is { Length: > 0 } key
        ? (url, key)
        : throw new InvalidOperationException("Define las variables de entorno APPCONFIG_URL y APPCONFIG_KEY.");

static async Task<int> PublicarAsync(string clave, string[] resto, bool quitar = false)
{
    string? valor = null,
        comentario = null;
    var (tipo, stdin) = ("Texto", false);
    for (var i = 0; i < resto.Length; i++)
        switch (resto[i])
        {
            case "--stdin" when !quitar:
                stdin = true;
                break;
            case "--tipo" when !quitar && i + 1 < resto.Length:
                tipo = resto[++i];
                break;
            case "--comentario" when i + 1 < resto.Length:
                comentario = resto[++i];
                break;
            case var texto when !quitar && valor is null && !stdin:
                valor = texto;
                break;
            default:
                return Fallar($"No se entiende '{resto[i]}'. Usa: appconfig --help");
        }
    // En los argumentos quedaría en el historial del shell y a la vista de otros procesos.
    if (tipo.Equals("Secreto", StringComparison.OrdinalIgnoreCase) && !stdin)
        return Fallar("Pasa los secretos por la entrada estándar, con --stdin.");
    if (stdin && valor is not null)
        return Fallar("Usa el valor o --stdin, no los dos.");
    if (stdin)
        valor = (await new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false)).ReadToEndAsync()).TrimEnd(
            '\r',
            '\n'
        );
    if (!quitar && valor is null)
        return Fallar("Falta el valor.");
    var (url, key) = Conexion();
    using var cliente = new AppConfigCliente(url, key);
    var resultado = await cliente.PublicarAsync([new CambioConfiguracion(clave, tipo, valor)], comentario);
    var publicada = resultado.Propuesta is null;
    Console.WriteLine(publicada ? $"Versión {resultado.Version}." : "El entorno necesita aprobación: propuesta enviada.");
    return 0;
}

static Dictionary<string, string> Variables(IEnumerable<KeyValuePair<string, string?>> valores)
{
    // En Windows las variables no distinguen mayúsculas: "a.b" y "A-B" también chocarían.
    var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var (clave, valor) in valores)
    {
        // Las claves de un objeto JSON son libres: se limpian para que nada se cuele en el eval del shell.
        var nombre = Regex.Replace(clave.Replace(":", "__"), "[^A-Za-z0-9_]", "_");
        if (nombre.Length == 0 || char.IsAsciiDigit(nombre[0]))
            nombre = "_" + nombre;
        if (!variables.TryAdd(nombre, valor ?? ""))
            throw new InvalidOperationException($"Dos claves dan la misma variable de entorno: {nombre}.");
    }
    return variables;
}

static async Task<int> EjecutarAsync(string programa, string[] argumentos)
{
    var inicio = new ProcessStartInfo(programa, argumentos) { UseShellExecute = false };
    foreach (var (nombre, valor) in Variables(await LeerAsync()))
        inicio.Environment[nombre] = valor;
    inicio.Environment.Remove("APPCONFIG_KEY"); // El programa recibe sus valores; la credencial no le hace falta.
    Console.CancelKeyPress += (_, e) => e.Cancel = true; // Ctrl+C lo recibe el programa, que decide cómo terminar.
    using var proceso = Process.Start(inicio)!;
    await proceso.WaitForExitAsync();
    return proceso.ExitCode;
}

static int Fallar(string mensaje)
{
    Console.Error.WriteLine("Error: " + mensaje);
    return 1;
}
